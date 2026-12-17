namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>サイトの API 呼び出し数（<c>Sites.ApiCount</c>）と、その集計日（<c>Sites.ApiCountDate</c>）。</summary>
public sealed record SiteApiCount(long SiteId, int ApiCount, DateTime? ApiCountDate);
