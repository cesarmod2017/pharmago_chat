using Microsoft.EntityFrameworkCore;
using PharmaGo.Chat.Grpc.Configurations;
using PharmaGo.Chat.Grpc.Data.Context;
using PharmaGo.Chat.Grpc.Services.AI;
using PharmaGo.Chat.Grpc.Services.Chat;
using PharmaGo.Chat.Grpc.Services.Prompts;
using PharmaGo.Chat.Grpc.Services.RAG;
using PharmaGo.Chat.Grpc.Services.Support;
using Polly;
using Polly.Extensions.Http;
using StackExchange.Redis;

// Enable legacy timestamp behavior for Npgsql
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

// ============================================================================
// Configuration
// ============================================================================
var chatSettings = builder.Configuration.GetSection("ChatSettings").Get<ChatSettings>() ?? new ChatSettings();

DopplerSettings.Fill(chatSettings);

// "dotnet ef" também executa este arquivo, e criar uma migração não precisa de banco nem de Redis
if (!EF.IsDesignTime)
{
    DopplerSettings.EnsureConfigured(
        ("CHAT_DB_HOST", chatSettings.Postgres.Host),
        ("CHAT_DB_NAME", chatSettings.Postgres.Database),
        ("CHAT_DB_USER", chatSettings.Postgres.User),
        ("CHAT_DB_PASSWORD", chatSettings.Postgres.Password),
        ("REDIS_HOST", chatSettings.Redis.Host));

    if (string.IsNullOrWhiteSpace(chatSettings.AI.OpenAI.ApiKey))
        Console.WriteLine("[CONFIG] OPENAI_API_KEY não foi definida: os modelos GPT e a busca em documentos vão falhar.");
    if (string.IsNullOrWhiteSpace(chatSettings.AI.Claude.ApiKey))
        Console.WriteLine("[CONFIG] CLAUDE_API_KEY não foi definida: os modelos Claude vão falhar.");
}

var postgresConnectionString = chatSettings.Postgres.GetConnectionString();

builder.Services.AddSingleton(chatSettings);

builder.Services.Configure<ChatSettings>(builder.Configuration.GetSection("ChatSettings"));
builder.Services.AddSingleton(chatSettings);

// ============================================================================
// PostgreSQL with pgVector
// ============================================================================
Console.WriteLine("[CONFIG] Configuring PostgreSQL with pgVector...");
builder.Services.AddDbContext<ChatDbContext>(options =>
{
    options.UseNpgsql(postgresConnectionString, npgsqlOptions =>
    {
        npgsqlOptions.UseVector();
        npgsqlOptions.CommandTimeout(chatSettings.Postgres.CommandTimeout);
        npgsqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(30),
            errorCodesToAdd: null);
    });
});

// ============================================================================
// Redis
// ============================================================================
Console.WriteLine("[CONFIG] Configuring Redis...");
Console.WriteLine($"[REDIS] Host: {chatSettings.Redis.GetEndpoint()}");

var redisConfig = ConfigurationOptions.Parse(chatSettings.Redis.GetEndpoint());
redisConfig.User = string.IsNullOrWhiteSpace(chatSettings.Redis.User) ? null : chatSettings.Redis.User.Trim();
redisConfig.Password = chatSettings.Redis.Password;
redisConfig.DefaultDatabase = chatSettings.Redis.Database;
redisConfig.ConnectTimeout = chatSettings.Redis.ConnectTimeout;
redisConfig.SyncTimeout = chatSettings.Redis.SyncTimeout;
redisConfig.AbortOnConnectFail = chatSettings.Redis.AbortOnConnectFail;
redisConfig.AllowAdmin = chatSettings.Redis.AllowAdmin;

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    return ConnectionMultiplexer.Connect(redisConfig);
});
builder.Services.AddSingleton<IChatCacheService, RedisCacheService>();
builder.Services.AddScoped<IPromptCacheService, PromptCacheService>();

// ============================================================================
// HTTP Clients for AI APIs
// ============================================================================
Console.WriteLine("[CONFIG] Configuring HTTP Clients for AI APIs...");

// Retry policy for HTTP clients
var retryPolicy = HttpPolicyExtensions
    .HandleTransientHttpError()
    .WaitAndRetryAsync(3, retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)));

var timeoutPolicy = Policy.TimeoutAsync<HttpResponseMessage>(TimeSpan.FromMinutes(5));

// Claude HTTP Client
builder.Services.AddHttpClient<ClaudeService>("Claude", client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/");
    client.Timeout = TimeSpan.FromMinutes(5);
})
.AddPolicyHandler(retryPolicy)
.AddPolicyHandler(timeoutPolicy);

// OpenAI HTTP Client
builder.Services.AddHttpClient("OpenAI", client =>
{
    client.BaseAddress = new Uri("https://api.openai.com/");
    client.Timeout = TimeSpan.FromMinutes(5);
})
.AddPolicyHandler(retryPolicy)
.AddPolicyHandler(timeoutPolicy);

// ============================================================================
// Application Services
// ============================================================================
Console.WriteLine("[CONFIG] Registering application services...");

// AI Services
builder.Services.AddSingleton<IAIServiceFactory, AIServiceFactory>();
builder.Services.AddTransient<ClaudeService>();

// RAG Service
builder.Services.AddScoped<IRagService, RagService>();

// ============================================================================
// gRPC Configuration
// ============================================================================
Console.WriteLine("[CONFIG] Configuring gRPC...");

builder.Services.AddGrpc(options =>
{
    options.MaxReceiveMessageSize = 50 * 1024 * 1024; // 50 MB
    options.MaxSendMessageSize = 50 * 1024 * 1024; // 50 MB
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

builder.Services.AddGrpcReflection();

// ============================================================================
// CORS
// ============================================================================
// Configura a política de CORS para gRPC-Web (compatível com PharmaGo.Grpc)
builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy =>
    {
        policy
            .AllowAnyOrigin() // Substitua por WithOrigins("http://localhost:3000") em produção
            .AllowAnyMethod()
            .AllowAnyHeader()
            .WithExposedHeaders(
                "Grpc-Status",
                "Grpc-Message",
                "Grpc-Encoding",
                "Grpc-Accept-Encoding",
                "Content-Grpc-Status",
                "Content-Grpc-Message",
                "Content-Grpc-Encoding");
    });
});

// ============================================================================
// Health Checks
// ============================================================================
builder.Services.AddHealthChecks()
    .AddNpgSql(postgresConnectionString, name: "postgres")
    .AddRedis(sp => sp.GetRequiredService<IConnectionMultiplexer>(), name: "redis");

// ============================================================================
// Kestrel Configuration (compatível com PharmaGo.Grpc)
// ============================================================================
builder.WebHost.ConfigureKestrel(options =>
{
    // Limites de conexão e tamanho de mensagem
    options.Limits.MaxConcurrentConnections = 200;
    options.Limits.MaxConcurrentUpgradedConnections = 200;
    options.Limits.MaxRequestBodySize = 50 * 1024 * 1024; // 50 MB

    // Timeouts alinhados com cliente Flutter gRPC
    options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(30);
    options.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(5);

    // Desabilita rate limiting para long-lived gRPC streams
    options.Limits.MinRequestBodyDataRate = null;
    options.Limits.MinResponseDataRate = null;

    // Configurações HTTP/2 específicas para gRPC keepalive
    options.Limits.Http2.KeepAlivePingDelay = TimeSpan.FromSeconds(30);
    options.Limits.Http2.KeepAlivePingTimeout = TimeSpan.FromSeconds(20);
    options.Limits.Http2.MaxStreamsPerConnection = 100;
    options.Limits.Http2.MaxFrameSize = 16384; // 16 KB
    options.Limits.Http2.HeaderTableSize = 4096; // 4 KB
    options.Limits.Http2.InitialConnectionWindowSize = 128 * 1024; // 128 KB
    options.Limits.Http2.InitialStreamWindowSize = 96 * 1024; // 96 KB

    // Configuração HTTP/2 Cleartext (h2c) para gRPC atrás de proxy com terminação SSL
    // Quando Nginx faz terminação SSL, a comunicação interna é HTTP sem TLS
    // gRPC nativo requer HTTP/2, enquanto gRPC-Web pode usar HTTP/1.1 ou HTTP/2
    Console.WriteLine("[KESTREL] Configurando HTTP/2 para gRPC nativo");
    options.ConfigureEndpointDefaults(listenOptions =>
    {
        listenOptions.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http2;
    });
});

// ============================================================================
// Build Application
// ============================================================================
var app = builder.Build();

// ============================================================================
// Middleware Pipeline
// ============================================================================
var logger = app.Services.GetRequiredService<ILogger<Program>>();

app.Use(async (context, next) =>
{
    logger.LogDebug("[REQUEST] {Method} {Path} - Protocol: {Protocol}",
        context.Request.Method, context.Request.Path, context.Request.Protocol);
    await next.Invoke();
    logger.LogDebug("[RESPONSE] {Path} - Status: {Status}",
        context.Request.Path, context.Response.StatusCode);
});

app.UseRouting();
app.UseCors("CorsPolicy");
app.UseGrpcWeb(new GrpcWebOptions { DefaultEnabled = true });

// ============================================================================
// Map Endpoints
// ============================================================================
app.MapHealthChecks("/health");

// gRPC Services
app.MapGrpcService<ChatGrpcService>().RequireCors("CorsPolicy").EnableGrpcWeb();
app.MapGrpcService<RagGrpcService>().RequireCors("CorsPolicy").EnableGrpcWeb();
app.MapGrpcService<SupportGrpcService>().RequireCors("CorsPolicy").EnableGrpcWeb();
app.MapGrpcService<PromptGrpcService>().RequireCors("CorsPolicy").EnableGrpcWeb();

if (app.Environment.IsDevelopment())
{
    app.MapGrpcReflectionService();
}

app.MapGet("/", () => "PharmaGo.Chat.Grpc - Communication with gRPC endpoints must be made through a gRPC client.");



Console.WriteLine("Starting migrations...");
app.ApplyDatabaseMigrations();
Console.WriteLine("Starting application...");
// ============================================================================
// Run Application
// ============================================================================
Console.WriteLine("[STARTUP] PharmaGo.Chat.Grpc is starting...");


await app.RunAsync();
