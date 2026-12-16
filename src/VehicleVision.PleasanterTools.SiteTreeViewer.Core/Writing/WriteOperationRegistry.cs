using System.Text.RegularExpressions;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Writing;

/// <summary>登録された書き込みの操作。キーは小文字・数字・ハイフンで、重複しない。</summary>
public sealed partial class WriteOperationRegistry
{
    private readonly Dictionary<string, IWriteOperation> _operations = new(StringComparer.Ordinal);

    public WriteOperationRegistry(IEnumerable<IWriteOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        foreach (var op in operations)
        {
            if (!KeyPattern().IsMatch(op.Key))
            {
                throw new InvalidOperationException($"The write operation key '{op.Key}' must be lower-case letters, digits and hyphens.");
            }

            if (!_operations.TryAdd(op.Key, op))
            {
                throw new InvalidOperationException($"The write operation key '{op.Key}' is registered twice.");
            }
        }
    }

    public IReadOnlyCollection<IWriteOperation> All => _operations.Values;

    public IWriteOperation? Find(string key) => _operations.GetValueOrDefault(key);

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex KeyPattern();
}
