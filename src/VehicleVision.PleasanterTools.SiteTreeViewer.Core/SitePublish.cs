namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core;

/// <summary>サイトの公開の設定（<c>Sites.Publish</c>）。<c>true</c> は、ログインなしで、そのサイトの内容を読み取れる公開。</summary>
public sealed record SitePublish(long SiteId, bool Publish);
