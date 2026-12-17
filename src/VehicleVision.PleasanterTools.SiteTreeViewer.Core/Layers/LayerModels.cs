namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// レイヤーが受け取る引数（例: 利用者のアクセスの利用者）。<paramref name="Kind"/> は画面の入力部品の種類（<c>user</c>・<c>site</c>）。
/// <paramref name="Required"/> が <c>false</c> なら、選ばなくても読み込める（選ぶと、印が増える）。
/// </summary>
public sealed record LayerParameter(string Name, string Kind, string Label, bool Required = true);

/// <summary>レイヤーの定義。画面のボタン（名前・アイコン・説明）と、必要な引数。</summary>
public sealed record LayerDefinition(
    string Id,
    string Name,
    string Icon,
    string Description,
    int Order,
    IReadOnlyList<LayerParameter> Parameters);

/// <summary>カードの下辺に重ねるピル。クリックで、そのサイトの詳細欄を開く。</summary>
public sealed record BadgeMark(string Label, string Icon);

/// <summary>カードの右上の丸印。<paramref name="State"/> は <c>ok</c> / <c>deny</c> / <c>unknown</c>。</summary>
public sealed record CornerMark(string State, string Icon, string Label);

/// <summary>1 サイトにレイヤーが付ける印。使わない項目は <c>null</c>。</summary>
public sealed record NodeMark
{
    /// <summary>カードのサブ行の文言。</summary>
    public string? SubLabel { get; init; }

    /// <summary>同じ値のサイトをまとまり（点線の輪郭・同じ色）にする。値は <see cref="LayerResult.Groups"/> のキー。</summary>
    public string? Group { get; init; }

    /// <summary>親から来る枝の見え方。<c>solid</c>（実線・まとまりの色）/ <c>dotted</c>（灰色の点線）。</summary>
    public string? Branch { get; init; }

    /// <summary>枝に添える印（例: ✂）。</summary>
    public string? BranchSymbol { get; init; }

    /// <summary>枝の印の読み上げ・ツールチップ用の文言。</summary>
    public string? BranchSymbolLabel { get; init; }

    public BadgeMark? Badge { get; init; }

    public CornerMark? Corner { get; init; }

    /// <summary>薄く表示する。</summary>
    public bool Dim { get; init; }
}

/// <summary>まとまり（凡例の 1 項目）。</summary>
public sealed record GroupDefinition(string Key, string Label, long? SiteId);

/// <summary>詳細欄の 1 項目。<paramref name="SiteId"/> があれば、ツリー上のそのサイトへのリンクにする。</summary>
public sealed record DetailItem(string Label, string Value, string? Icon = null, long? SiteId = null);

public sealed record DetailSection(string Title, IReadOnlyList<DetailItem> Items, string? Note = null);

/// <summary>レイヤーの読み取り結果。キーはサイト ID。</summary>
public sealed record LayerResult(
    string LayerId,
    IReadOnlyDictionary<long, NodeMark> Nodes,
    IReadOnlyDictionary<long, IReadOnlyList<DetailSection>> Details,
    IReadOnlyList<GroupDefinition> Groups,
    IReadOnlyList<string> Notes);
