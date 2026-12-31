using Npgsql;

namespace PharmaGo.Chat.Grpc.Configurations;

public class ChatSettings
{
    public AISettings AI { get; set; } = new();
    public RedisSettings Redis { get; set; } = new();
    public PostgresSettings Postgres { get; set; } = new();
    public EmbeddingSettings Embedding { get; set; } = new();
    public SessionSettings Session { get; set; } = new();
}

public class AISettings
{
    public string DefaultModel { get; set; } = "claude";
    public ClaudeSettings Claude { get; set; } = new();
    public OpenAISettings OpenAI { get; set; } = new();
}

public class ClaudeSettings
{
    public string? ApiKey { get; set; }
    public string ApiUrl { get; set; } = "https://api.anthropic.com/v1/messages";
    public string Model { get; set; } = "claude-sonnet-4-20250514";
    public int MaxTokens { get; set; } = 4096;
    public float Temperature { get; set; } = 0.7f;
    public string ApiVersion { get; set; } = "2023-06-01";
}

public class OpenAISettings
{
    public string? ApiKey { get; set; }
    public string ApiUrl { get; set; } = "https://api.openai.com/v1/chat/completions";
    public Dictionary<string, string> Models { get; set; } = new()
    {
        { "gpt-5.0", "gpt-5-0" },
        { "gpt-5.1", "gpt-5-1-preview" },
        { "gpt-4.1", "gpt-4.1-2025-04-14" }
    };
    public int MaxTokens { get; set; } = 4096;
    public float Temperature { get; set; } = 0.7f;
}

public class RedisSettings
{
    /// <summary>Host, com ou sem a porta (<c>redis:6379</c>). Para conectar, use <see cref="GetEndpoint"/>.</summary>
    public string? Host { get; set; } = "localhost:6379";
    /// <summary>Opcional: usada quando <see cref="Host"/> vem sem a porta.</summary>
    public string? Port { get; set; }
    /// <summary>Usuário do Redis (ACL). Vazio = autentica só com a senha.</summary>
    public string? User { get; set; }
    public string? Password { get; set; }
    public int Database { get; set; } = 0;
    public int ConnectTimeout { get; set; } = 30000;
    public int SyncTimeout { get; set; } = 30000;
    public bool AbortOnConnectFail { get; set; } = false;
    public bool AllowAdmin { get; set; } = true;
    public int SessionExpirationMinutes { get; set; } = 60;
    public int HistoryExpirationHours { get; set; } = 24;

    public string GetEndpoint()
    {
        if (string.IsNullOrWhiteSpace(Host))
            return "localhost:6379";
        return Host.Contains(':') || string.IsNullOrWhiteSpace(Port) ? Host.Trim() : $"{Host.Trim()}:{Port.Trim()}";
    }
}

public class PostgresSettings
{
    public string? Host { get; set; }
    public string? Port { get; set; }
    public string? Database { get; set; }
    public string? User { get; set; }
    public string? Password { get; set; }
    /// <summary>Pool e tempos limite. Endereço e senha ficam nos campos acima.</summary>
    public string Options { get; set; } = string.Empty;
    public int MaxPoolSize { get; set; } = 30;
    public int MinPoolSize { get; set; } = 5;
    public int CommandTimeout { get; set; } = 120;

    /// <remarks>Montada campo a campo: uma senha com <c>;</c> ou <c>=</c> não quebra a conexão.</remarks>
    public string GetConnectionString()
        => new NpgsqlConnectionStringBuilder(Options)
        {
            Host = Host?.Trim(),
            Port = int.TryParse(Port, out var port) ? port : NpgsqlConnection.DefaultPort,
            Database = Database?.Trim(),
            Username = User?.Trim(),
            Password = Password
        }.ConnectionString;
}

public class EmbeddingSettings
{
    public string Provider { get; set; } = "openai"; // openai or custom
    public string Model { get; set; } = "text-embedding-3-small";
    public int Dimensions { get; set; } = 1536;
    public int MaxChunkSize { get; set; } = 500;
    public int ChunkOverlap { get; set; } = 50;
    public float DefaultSimilarityThreshold { get; set; } = 0.3f; // Lowered from 0.7 - semantic similarity rarely exceeds 0.5
    public int DefaultTopK { get; set; } = 5;
}

public class SessionSettings
{
    public int MaxIdleMinutes { get; set; } = 30;
    public int MaxSessionDurationMinutes { get; set; } = 120;
    public int MaxHistoryMessages { get; set; } = 50;
}
