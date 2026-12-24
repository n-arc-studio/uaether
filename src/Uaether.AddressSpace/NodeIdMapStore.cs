using System.Text.Json;
using System.Text.Json.Serialization;

namespace Uaether.AddressSpace;

/// <summary>
/// <see cref="NodeIdMap"/> を JSON ファイルへ永続化する（→ Issue #5 / DESIGN.md §4.1.3）。
/// <para>
/// 自動採番の進み（<c>next_user_numeric_id</c>）を保存するため、再起動後も
/// 削除済み NodeId へ巻き戻らない。ファイルは <c>Uaether:AddressSpace:NodeIdMapPath</c> で指定する。
/// </para>
/// </summary>
public static class NodeIdMapStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// 台帳を JSON ファイルへ保存する。親ディレクトリがなければ作成する。
    /// </summary>
    /// <param name="path">保存先パス。</param>
    /// <param name="map">保存する台帳。</param>
    public static void Save(string path, NodeIdMap map)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(map);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(map.ExportState(), JsonOptions));
    }

    /// <summary>
    /// JSON ファイルから台帳へ状態を復元する。ファイルがなければ何もしない（初回起動）。
    /// </summary>
    /// <param name="path">読み込み元パス。</param>
    /// <param name="map">復元先の台帳。</param>
    public static void Load(string path, NodeIdMap map)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(map);

        if (!File.Exists(path))
        {
            return;
        }

        NodeIdMapState? state;
        try
        {
            state = JsonSerializer.Deserialize<NodeIdMapState>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new AddressSpaceException($"NodeIdMap ファイル '{path}' を解析できません（→ Issue #5）", ex);
        }

        map.ImportState(state);
    }
}
