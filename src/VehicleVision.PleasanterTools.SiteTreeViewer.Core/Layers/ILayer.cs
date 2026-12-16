using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Layers;

/// <summary>
/// ツリーに重ねるレイヤー。<b>新しいレイヤーは、この実装を 1 つ足して <see cref="LayerServiceCollectionExtensions.AddLayer{TLayer}"/> で登録するだけ</b>
/// （ベースのツリーは触らない。手順は <c>_documents/レイヤーの足し方.md</c>）。
/// </summary>
public interface ILayer
{
    LayerDefinition Definition { get; }

    /// <summary>このレイヤーに必要なデータだけを読み、サイト ID ごとの印と詳細を返す。有効にされた時だけ呼ばれる（遅延読み込み）。</summary>
    Task<LayerResult> LoadAsync(
        LayerContext context,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken);
}

/// <summary>登録されたレイヤーの一覧。</summary>
public sealed class LayerRegistry
{
    private readonly Dictionary<string, ILayer> _layers;

    public LayerRegistry(IEnumerable<ILayer> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        _layers = new Dictionary<string, ILayer>(StringComparer.Ordinal);
        foreach (var layer in layers)
        {
            if (!_layers.TryAdd(layer.Definition.Id, layer))
            {
                throw new InvalidOperationException($"The layer id '{layer.Definition.Id}' is registered twice.");
            }
        }
    }

    public IReadOnlyList<LayerDefinition> Definitions =>
        _layers.Values.Select(l => l.Definition).OrderBy(d => d.Order).ThenBy(d => d.Id, StringComparer.Ordinal).ToList();

    public ILayer? Find(string id) => _layers.GetValueOrDefault(id);
}

public static class LayerServiceCollectionExtensions
{
    /// <summary>レイヤーを登録する。</summary>
    public static IServiceCollection AddLayer<TLayer>(this IServiceCollection services)
        where TLayer : class, ILayer
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILayer, TLayer>());
        return services;
    }

    /// <summary>標準の 4 レイヤー（承継状態・権限の中身・利用者のアクセス・点検）と、レイヤーの一覧を登録する。</summary>
    public static IServiceCollection AddSiteTreeViewerLayers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLayer<InheritanceLayer>();
        services.AddLayer<PermissionsLayer>();
        services.AddLayer<AccessLayer>();
        services.AddLayer<InspectionLayer>();
        services.TryAddSingleton<LayerRegistry>();
        return services;
    }
}
