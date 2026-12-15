using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class PermissionBitsTests
{
    [Theory]
    [InlineData(1L, "読み取りのみ")]
    [InlineData(31L, "読み書き")]
    [InlineData(255L, "リーダー")]
    [InlineData(511L, "管理者")]
    public void 既定のパターンは名前になる(long type, string expected) =>
        Assert.Equal(expected, PermissionBits.PatternName(type));

    [Fact]
    public void 既定のパターンに当たらない値は名前を持たず_ビットの名前だけを出す()
    {
        Assert.Null(PermissionBits.PatternName(5));
        Assert.Equal("読み取り・更新", PermissionBits.Describe(5));
    }

    [Fact]
    public void 読み書きは_読み取り_作成_更新_削除_メール送信()
    {
        Assert.Equal(["読み取り", "作成", "更新", "削除", "メール送信"], PermissionBits.Names(31));
        Assert.Equal("読み書き: 読み取り・作成・更新・削除・メール送信", PermissionBits.Describe(31));
    }

    [Fact]
    public void ゼロは権限なし_テナント管理などの別枠のビットは名前にしない()
    {
        Assert.Equal("権限なし", PermissionBits.Describe(0));
        Assert.Empty(PermissionBits.Names(1073741824));
    }
}
