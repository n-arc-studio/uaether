using System.Text.Json;
using Uaether.Security;

namespace Uaether.Host.Web;

/// <summary>
/// 実行時作成ユーザーの永続ストア（→ Issue #56 / §9.8「ユーザー 0 名 → 初回管理者作成」）。
/// 設定宣言（<c>Uaether:Security:Users</c>）とは別に、データルート配下の JSON へ保存する
/// （ユーザー・権限の正本 DB 化は #31 / #33 の範囲、当面は設定宣言とマージして使う）。
/// </summary>
public sealed class FileUserStore(string path)
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly Lock _gate = new();

    /// <summary>保存済みのユーザー。</summary>
    public IReadOnlyList<SecurityOptions.UserConfig> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(path))
            {
                return [];
            }

            try
            {
                using var stream = File.OpenRead(path);
                return JsonSerializer.Deserialize<List<SecurityOptions.UserConfig>>(stream, SerializerOptions) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }

    /// <summary>ユーザーを追加して保存する。</summary>
    /// <param name="user">追加するユーザー。</param>
    public void Add(SecurityOptions.UserConfig user)
    {
        lock (_gate)
        {
            var users = Load().ToList();
            if (users.Any(u => string.Equals(u.Id, user.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"ユーザーは既に存在します: {user.Id}");
            }

            users.Add(user);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Create(path);
            JsonSerializer.Serialize(stream, users, SerializerOptions);
        }
    }
}
