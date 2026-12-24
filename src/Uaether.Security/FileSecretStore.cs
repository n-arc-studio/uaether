using System.Text.Json;

namespace Uaether.Security;

/// <summary>
/// JSON ファイルに暗号化して保存する秘密ストア（→ DESIGN.md §9.4）。
/// 値は <see cref="ISecretProtector"/> で暗号化するため、ファイル上に平文は残らない。
/// 表示には常に <see cref="Mask"/> を返し、平文を再表示しない。
/// </summary>
public sealed class FileSecretStore : ISecretStore
{
    /// <summary>表示用マスク（平文・長さを漏らさない固定値、→ §9.4「画面には再表示しない」）。</summary>
    public const string Mask = "********";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly ISecretProtector _protector;
    private readonly Dictionary<string, string> _entries;
    private readonly Lock _sync = new();

    /// <summary>
    /// ストアを初期化する。
    /// </summary>
    /// <param name="filePath">暗号化された秘密を格納する JSON ファイルのパス。</param>
    /// <param name="protector">暗号化プロバイダ。</param>
    public FileSecretStore(string filePath, ISecretProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(protector);

        _filePath = filePath;
        _protector = protector;
        _entries = Load(filePath);
    }

    /// <inheritdoc />
    public void SetSecret(string name, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(plaintext);

        lock (_sync)
        {
            _entries[name] = _protector.Protect(plaintext);
            Save();
        }
    }

    /// <inheritdoc />
    public bool TryGet(string name, out string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (_sync)
        {
            if (_entries.TryGetValue(name, out var protectedValue))
            {
                plaintext = _protector.Unprotect(protectedValue);
                return true;
            }
        }

        plaintext = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetMasked(string name, out string masked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (_sync)
        {
            if (_entries.ContainsKey(name))
            {
                masked = Mask;
                return true;
            }
        }

        masked = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetNames()
    {
        lock (_sync)
        {
            return [.. _entries.Keys];
        }
    }

    /// <inheritdoc />
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (_sync)
        {
            if (_entries.Remove(name))
            {
                Save();
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, string> Load(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return loaded is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            // 破損時は空として扱う（平文を露出しない）。
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_filePath, JsonSerializer.Serialize(_entries, JsonOptions));
    }
}
