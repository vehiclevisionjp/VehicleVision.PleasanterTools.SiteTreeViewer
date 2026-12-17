using System.Globalization;
using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Data;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// ボリューム（Issue #95）。サイトごとに、レコード数（上限つき）・最終更新・添付の数と容量を示し、使われていないサイト・大きなサイトを見つける。
/// 定義・性能は <c>_documents/サイトのボリューム.md</c>。
/// </summary>
public sealed class VolumeLayer : ILayer
{
    public const string LayerId = "volume";

    /// <summary>レコード数の表示の上限。これを超えたら「1000 件以上」と表示する（#53 の推奨）。</summary>
    public const int RecordLimit = 1000;

    /// <summary>最終更新から、この日数を過ぎたら「長く更新のないサイト」とする。</summary>
    public const int StaleDays = 365;

    /// <summary>添付の合計がこの容量（1 GiB）以上なら「大きなサイト」とする。</summary>
    public const long LargeBytes = 1024L * 1024 * 1024;

    /// <summary>添付の集計（全表の走査で重い）を使い回す時間。レコード数と最終更新は、キャッシュせず、表示の都度に読む。</summary>
    public static readonly TimeSpan AttachmentCacheTtl = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<int, (DateTimeOffset At, IReadOnlyList<SiteAttachmentRow> Rows)> _cache = [];

    public VolumeLayer()
        : this(TimeProvider.System)
    {
    }

    internal VolumeLayer(TimeProvider time)
    {
        _time = time;
    }

    public LayerDefinition Definition { get; } = new(
        LayerId,
        "ボリューム",
        "database",
        "サイトのレコード数・最終更新・添付の数と容量を示し、使われていないサイト・大きなサイトを見つける",
        150,
        []);

    public async Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var reader = context.Reader as ISiteVolumeReader
            ?? throw new InvalidOperationException("The reader cannot read the site volumes.");
        var sites = await context.SitesAsync(cancellationToken).ConfigureAwait(false);
        var records = await reader.GetRecordStatsAsync(RecordLimit, cancellationToken).ConfigureAwait(false);
        var (attachments, at) = await AttachmentsAsync(reader, cancellationToken).ConfigureAwait(false);
        return Build(sites, records, attachments, _time.GetUtcNow(), at);
    }

    private async Task<(IReadOnlyList<SiteAttachmentRow> Rows, DateTimeOffset At)> AttachmentsAsync(ISiteVolumeReader reader, CancellationToken cancellationToken)
    {
        var key = reader.VolumeTenantId ?? int.MinValue;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (_cache.TryGetValue(key, out var hit) && now - hit.At < AttachmentCacheTtl)
            {
                return (hit.Rows, hit.At);
            }

            var rows = await reader.GetAttachmentRowsAsync(cancellationToken).ConfigureAwait(false);
            _cache[key] = (now, rows);
            return (rows, now);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>バイト数を、人が読める単位（B・KB・MB・GB・TB。1024 区切り）にする。</summary>
    internal static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{(long)value} B"
            : $"{value.ToString("0.0", CultureInfo.InvariantCulture)} {units[unit]}";
    }

    internal static string FormatCount(long count) =>
        count > RecordLimit ? $"{RecordLimit.ToString(CultureInfo.InvariantCulture)} 件以上" : $"{count.ToString(CultureInfo.InvariantCulture)} 件";

    private static string BinaryTypeLabel(string? type) => type switch
    {
        "Attachments" => "添付ファイル",
        "Images" => "本文の画像",
        "SiteImage" => "サイトの画像",
        _ => type ?? "（不明）",
    };

    internal static LayerResult Build(
        IReadOnlyList<SiteNode> sites,
        IReadOnlyList<SiteRecordStat> records,
        IReadOnlyList<SiteAttachmentRow> attachments,
        DateTimeOffset now,
        DateTimeOffset attachmentsAt)
    {
        var inTree = sites.Select(s => s.SiteId).ToHashSet();
        var recordBySite = records.Where(r => inTree.Contains(r.SiteId)).ToDictionary(r => r.SiteId);
        var attachBySite = attachments.Where(a => inTree.Contains(a.SiteId)).GroupBy(a => a.SiteId).ToDictionary(g => g.Key, g => g.ToList());
        var nodes = new Dictionary<long, NodeMark>();
        var details = new Dictionary<long, IReadOnlyList<DetailSection>>();

        foreach (var siteId in recordBySite.Keys.Union(attachBySite.Keys).Order())
        {
            recordBySite.TryGetValue(siteId, out var stat);
            attachBySite.TryGetValue(siteId, out var rows);
            rows ??= [];
            var attachCount = rows.Sum(r => r.Count);
            var attachSize = rows.Sum(r => r.TotalSize);
            var large = attachSize >= LargeBytes;
            var staleDays = stat?.LastUpdated is { } last ? (int?)Math.Max(0, (int)(now.UtcDateTime - last).TotalDays) : null;
            var stale = staleDays is >= StaleDays;
            var empty = stat is { Count: 0 };

            // カードの幅に収めるため、サブ行とピルは短くする（全文は詳細欄）
            var parts = new List<string>();
            if (stat is not null)
            {
                parts.Add(FormatCount(stat.Count));
            }

            parts.Add($"添付 {attachCount.ToString(CultureInfo.InvariantCulture)}");
            if (large)
            {
                parts.Add("▲ 大容量");
            }

            if (stale)
            {
                parts.Add($"⌛ {(staleDays ?? 0).ToString(CultureInfo.InvariantCulture)} 日");
            }
            else if (empty)
            {
                parts.Add("○ なし");
            }

            nodes[siteId] = new NodeMark
            {
                SubLabel = string.Join("・", parts),
                Badge = new BadgeMark(FormatSize(attachSize), large || stale ? "warning" : "database"),
            };
            var items = new List<DetailItem>();
            if (stat is not null)
            {
                items.Add(new DetailItem("レコード数", FormatCount(stat.Count), "database"));
                items.Add(new DetailItem(
                    "最終更新",
                    stat.LastUpdated is { } u ? $"{u.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}（{(staleDays ?? 0).ToString(CultureInfo.InvariantCulture)} 日前）{(stale ? " ⌛" : string.Empty)}" : "（レコードなし）",
                    "history"));
            }

            items.Add(new DetailItem("添付の数", attachCount.ToString(CultureInfo.InvariantCulture) + " 件", "file"));
            items.Add(new DetailItem("添付の容量", FormatSize(attachSize) + (large ? " ▲" : string.Empty), "cloud-upload"));
            var sections = new List<DetailSection> { new("ボリューム", items) };

            if (rows.Count > 0)
            {
                sections.Add(new DetailSection(
                    "添付の種類",
                    [.. rows.GroupBy(r => r.BinaryType).OrderByDescending(g => g.Sum(r => r.TotalSize))
                        .Select(g => new DetailItem(BinaryTypeLabel(g.Key), $"{g.Sum(r => r.Count).ToString(CultureInfo.InvariantCulture)} 件・{FormatSize(g.Sum(r => r.TotalSize))}", "folder"))]));
                var byExtension = rows
                    .GroupBy(r => string.IsNullOrEmpty(r.Extension) ? (string.IsNullOrEmpty(r.ContentType) ? "（拡張子なし）" : r.ContentType!) : "." + r.Extension!.TrimStart('.').ToLowerInvariant())
                    .Select(g => (Key: g.Key, Count: g.Sum(r => r.Count), Size: g.Sum(r => r.TotalSize)))
                    .OrderByDescending(x => x.Size)
                    .ToList();
                sections.Add(new DetailSection(
                    "添付の拡張子別（容量の大きい順）",
                    [.. byExtension.Take(10).Select(x => new DetailItem(x.Key, $"{x.Count.ToString(CultureInfo.InvariantCulture)} 件・{FormatSize(x.Size)}", "file"))],
                    byExtension.Count > 10 ? $"ほか {byExtension.Count - 10} 種類は省略しました" : null));
            }

            details[siteId] = sections;
        }

        var notes = new List<string>
        {
            $"レコード数は、{RecordLimit.ToString(CultureInfo.InvariantCulture)} 件を超えたら「{RecordLimit.ToString(CultureInfo.InvariantCulture)} 件以上」と表示します（正確な件数は数えません）。最終更新は、表示の都度に読みます",
            $"⌛ ＝ 最終更新から {StaleDays.ToString(CultureInfo.InvariantCulture)} 日以上（既定。最終更新は、レコードの更新日時の最大です。サイト自体の設定の更新は含みません）。▲ ＝ 添付の合計が {FormatSize(LargeBytes)} 以上（既定）",
            $"添付の集計は、重いので、{((int)AttachmentCacheTtl.TotalMinutes).ToString(CultureInfo.InvariantCulture)} 分まで使い回します（今回の集計: {attachmentsAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC）",
            "添付の容量は、Pleasanter が記録したファイルの大きさ（Size）の合計です。DB に置いたものも、ローカルフォルダなどの外部に置いたものも含みます。サムネイル・アイコンの大きさは含みません",
            "対象は、サイトのレコードの添付（添付ファイル・本文の画像）とサイトの画像です。ゴミ箱のレコード・サイトの添付、履歴の版、サイトに属さないファイル（利用者のアイコン・テナントのロゴなど）は含みません",
            "しきい値（日数・容量）は、画面では変えられません。表のないサイト（フォルダーなど）は、サイトの画像だけを数えます",
        };
        if (nodes.Count == 0)
        {
            notes.Insert(0, "レコードも添付もあるサイトは見つかりません");
        }

        return new LayerResult(LayerId, nodes, details, [], notes);
    }
}
