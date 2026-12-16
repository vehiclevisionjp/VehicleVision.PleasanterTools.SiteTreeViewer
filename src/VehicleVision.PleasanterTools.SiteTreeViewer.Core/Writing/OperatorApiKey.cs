namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>
/// Pleasanter の API キー（強い秘密情報）。<b>メモリ上だけで扱う。</b>
/// 文字列化・書式化・シリアライズ・例外の文言へ、値が出ないようにする（出るのは <see cref="Reveal"/> を呼んだ呼び出し側だけ）。
/// </summary>
public sealed class OperatorApiKey
{
    private readonly string _value;

    public OperatorApiKey(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        _value = value;
    }

    /// <summary>値を取り出す。DotNetClient へ渡す箇所だけで呼ぶ。</summary>
    public string Reveal() => _value;

    public override string ToString() => "[api-key]";
}
