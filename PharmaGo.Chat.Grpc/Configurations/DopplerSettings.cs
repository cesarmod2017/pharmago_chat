using System.Collections;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PharmaGo.Chat.Grpc.Configurations;

/// <summary>
/// Leitura das configurações no Doppler, uma vez por processo: trocar um valor exige reiniciar o serviço.
/// O valor do Doppler vence; o que faltar lá vem da variável de ambiente. Nenhuma mensagem traz valores ou o token.
/// </summary>
public static class DopplerSettings
{
    /// <summary><c>_FG</c> primeiro: numa máquina de desenvolvimento, <c>DOPPLER_TOKEN</c> pode ser de outra aplicação.</summary>
    private static readonly string[] TokenVariables = ["DOPPLER_TOKEN_FG", "DOPPLER_TOKEN"];

    private const int Attempts = 3;

    private static readonly object _lock = new();
    private static Dictionary<string, string>? _secrets;

    /// <summary>De onde vieram os valores, ou por que a leitura falhou.</summary>
    public static string Status { get; private set; } = string.Empty;

    /// <summary>Valor da chave, ou <c>null</c> se não existe ou está vazia no Doppler e no ambiente.</summary>
    public static string? Resolve(string key)
        => Informed(Secrets().GetValueOrDefault(key)) ?? Informed(Environment.GetEnvironmentVariable(key));

    /// <summary>Troca cada propriedade <c>${CHAVE}</c> do objeto, e dos objetos dentro dele, pelo valor da chave.</summary>
    /// <remarks>Chave sem valor vira <c>null</c>: o texto <c>${CHAVE}</c> passaria por senha ou endereço preenchido.</remarks>
    public static void Fill(object target)
    {
        foreach (var property in target.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0)
                continue;

            if (property.PropertyType == typeof(string))
            {
                if (property.CanWrite && property.GetValue(target) is string value
                    && value.StartsWith("${", StringComparison.Ordinal) && value.EndsWith('}'))
                    property.SetValue(target, Resolve(value[2..^1]));
            }
            else if (property.PropertyType.IsClass && !typeof(IEnumerable).IsAssignableFrom(property.PropertyType) && property.GetValue(target) is { } nested)
            {
                Fill(nested);
            }
        }
    }

    /// <summary>Impede a subida sem configuração, em vez de subir e falhar a cada chamada.</summary>
    /// <exception cref="InvalidOperationException">Traz só nomes, nunca valores.</exception>
    public static void EnsureConfigured(params (string Name, string? Value)[] required)
    {
        var missing = required.Where(x => string.IsNullOrWhiteSpace(x.Value)).Select(x => x.Name).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"[DOPPLER] O chat não pode subir. Faltam: {string.Join(", ", missing)}. Doppler: {Status}");
    }

    private static string? Informed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Dictionary<string, string> Secrets()
    {
        lock (_lock)
        {
            if (_secrets is not null)
                return _secrets;

            _secrets = Load();
            Console.WriteLine($"[DOPPLER] {Status}");
            return _secrets;
        }
    }

    private static Dictionary<string, string> Load()
    {
        var token = TokenVariables.Select(name => Informed(Environment.GetEnvironmentVariable(name))).FirstOrDefault(v => v is not null)?.Trim();
        if (token is null)
        {
            Status = "DOPPLER_TOKEN não foi definido. Usando apenas as variáveis de ambiente.";
            return [];
        }

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        for (var attempt = 1; ; attempt++)
        {
            var (secrets, transient) = Download(client, token);
            if (secrets is not null)
                return secrets;
            if (!transient || attempt == Attempts)
                return [];
            Thread.Sleep(TimeSpan.FromSeconds(attempt));
        }
    }

    private static (Dictionary<string, string>? Secrets, bool Transient) Download(HttpClient client, string token)
    {
        try
        {
            // O token de serviço (dp.st.) já é preso a um projeto e a uma configuração.
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.doppler.com/v3/configs/config/secrets/download?format=json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = client.Send(request);

            if (!response.IsSuccessStatusCode)
            {
                Status = $"Falha na leitura: o Doppler respondeu HTTP {(int)response.StatusCode}.";
                return (null, response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
                              || response.StatusCode >= HttpStatusCode.InternalServerError);
            }

            using var body = response.Content.ReadAsStream();
            var secrets = (JsonSerializer.Deserialize<Dictionary<string, string?>>(body) ?? [])
                .ToDictionary(p => p.Key, p => p.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            Status = $"{secrets.Count} variável(is) lida(s) de " +
                     $"{secrets.GetValueOrDefault("DOPPLER_PROJECT", "?")}/{secrets.GetValueOrDefault("DOPPLER_CONFIG", "?")}.";
            return (secrets, false);
        }
        catch (JsonException)
        {
            Status = "Falha na leitura: resposta em formato inesperado."; // a mensagem original pode repetir o conteúdo
            return (null, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            Status = $"Falha na leitura: sem conexão com o Doppler ({ex.GetType().Name}).";
            return (null, true);
        }
    }
}
