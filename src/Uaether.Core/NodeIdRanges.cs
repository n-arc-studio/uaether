namespace Uaether.Core;

/// <summary>
/// NodeId の割当範囲（→ DESIGN.md §4.1.1）。
/// 一度払い出した NodeId は永久に変わらない。履歴・監査・ブックマークが NodeId をキーにするため。
/// </summary>
public static class NodeIdRanges
{
    /// <summary>UA 標準ノード（ns=0）。読み取り専用。</summary>
    public const uint StandardNamespaceIndex = 0;

    /// <summary>UA 標準名前空間 URI（ns=0）。</summary>
    public const string StandardNamespaceUri = "http://opcfoundation.org/UA/";

    /// <summary>uaether 主名前空間（ns=1）。</summary>
    public const uint PrimaryNamespaceIndex = 1;

    /// <summary>システムノード（ServerStatus / SelfDiagnostics / FileTransfer 等）。製品が固定定義。</summary>
    public const uint SystemFirst = 1;
    public const uint SystemLast = 999;

    /// <summary>予約領域。ユーザーは使用不可。</summary>
    public const uint ReservedFirst = 1000;
    public const uint ReservedLast = 4999;

    /// <summary>ユーザー定義ノード。インポート時に自動採番し、一度払い出したら不変。</summary>
    public const uint UserFirst = 5000;
    public const uint UserLast = 9_999_999;

    /// <summary>ns>=2 はメーカー／ドライバ名前空間。urn: 単位で採番。</summary>
    public const uint ManufacturerFirstNamespaceIndex = 2;

    /// <summary>ns=1 の数値 NodeId がユーザー定義領域にあるかを返す。</summary>
    public static bool IsUserAllocatable(uint id) => id >= UserFirst && id <= UserLast;

    /// <summary>ns=1 の数値 NodeId が製品領域（システム + 予約）にあるかを返す。</summary>
    public static bool IsProductReserved(uint id) => id >= SystemFirst && id <= ReservedLast;
}
