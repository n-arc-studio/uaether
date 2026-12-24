using System.Text.Json;

namespace Uaether.Security;

/// <summary>
/// JSON ファイルに永続化する証明書信頼リスト / 承認キュー（→ DESIGN.md §9.5）。
/// </summary>
public sealed class FileCertificateTrustStore : ICertificateTrustStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Dictionary<string, CertificateTrustEntry> _entries;
    private readonly Lock _sync = new();

    /// <summary>
    /// ストアを初期化する。
    /// </summary>
    /// <param name="filePath">信頼リストを格納する JSON ファイルのパス。</param>
    public FileCertificateTrustStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        _entries = Load(filePath);
    }

    /// <inheritdoc />
    public CertificateTrustEntry AddPending(string fingerprint, string subject, string applicationUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);

        lock (_sync)
        {
            if (_entries.TryGetValue(fingerprint, out var existing))
            {
                return existing;
            }

            var entry = new CertificateTrustEntry(
                fingerprint, subject, applicationUri, CertificateTrustState.Pending, DateTimeOffset.UtcNow);
            _entries[fingerprint] = entry;
            Save();
            return entry;
        }
    }

    /// <inheritdoc />
    public bool Approve(string fingerprint) => Transition(fingerprint, CertificateTrustState.Trusted);

    /// <inheritdoc />
    public bool Reject(string fingerprint) => Transition(fingerprint, CertificateTrustState.Rejected);

    /// <inheritdoc />
    public bool IsTrusted(string fingerprint)
    {
        lock (_sync)
        {
            return _entries.TryGetValue(fingerprint, out var entry)
                && entry.State == CertificateTrustState.Trusted;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<CertificateTrustEntry> GetPending()
    {
        lock (_sync)
        {
            return [.. _entries.Values.Where(e => e.State == CertificateTrustState.Pending)];
        }
    }

    private bool Transition(string fingerprint, CertificateTrustState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);

        lock (_sync)
        {
            if (!_entries.TryGetValue(fingerprint, out var entry))
            {
                return false;
            }

            _entries[fingerprint] = entry with { State = state };
            Save();
            return true;
        }
    }

    private static Dictionary<string, CertificateTrustEntry> Load(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new Dictionary<string, CertificateTrustEntry>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var loaded = JsonSerializer.Deserialize<List<CertificateTrustEntry>>(json);
            var result = new Dictionary<string, CertificateTrustEntry>(StringComparer.OrdinalIgnoreCase);
            if (loaded is not null)
            {
                foreach (var entry in loaded)
                {
                    result[entry.Fingerprint] = entry;
                }
            }

            return result;
        }
        catch (JsonException)
        {
            return new Dictionary<string, CertificateTrustEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var list = _entries.Values.ToList();
        File.WriteAllText(_filePath, JsonSerializer.Serialize(list, JsonOptions));
    }
}
