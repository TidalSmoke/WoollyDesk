using WoollyDesk.Domain.Categories;
using Xunit;

namespace WoollyDesk.Domain.Tests;

public sealed class CategoryCatalogTests
{
    [Theory]
    [InlineData("学习 / 课程", CategoryId.Study)]
    [InlineData("学习", CategoryId.Study)]
    [InlineData("study", CategoryId.Study)]
    [InlineData("folder_study.ico", CategoryId.Study)]
    [InlineData("Study", CategoryId.Study)]
    [InlineData("工作 / 项目", CategoryId.Project)]
    [InlineData("图片 / 设计素材", CategoryId.Art)]
    [InlineData("下载 / 收藏", CategoryId.Collection)]
    [InlineData("临时 / 待整理", CategoryId.Temporary)]
    [InlineData("视频", CategoryId.Video)]
    public void TryParse_RecognizesChineseKeysAndResourceNames(string value, CategoryId expected)
    {
        Assert.True(CategoryCatalog.TryParse(value, out var category));
        Assert.Equal(expected, category);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("未知分类")]
    [InlineData("folder_unknown.ico")]
    [InlineData(null)]
    public void TryParse_RejectsUnknownValues(string? value)
    {
        Assert.False(CategoryCatalog.TryParse(value, out _));
    }

    [Fact]
    public void AllCategories_RoundTripThroughKey()
    {
        Assert.Equal(CategoryCatalog.Count, CategoryCatalog.All.Count);

        foreach (var definition in CategoryCatalog.All)
        {
            Assert.True(CategoryCatalog.TryParse(definition.Key, out var parsed));
            Assert.Equal(definition.Id, parsed);
            Assert.Equal("folder_" + definition.Key + ".ico", CategoryCatalog.IconFileName(definition.Id));
        }
    }

    [Fact]
    public void DisplayName_IsChinese()
    {
        Assert.Equal("学习 / 课程", CategoryCatalog.DisplayNameOf(CategoryId.Study));
        Assert.Equal("临时 / 待整理", CategoryCatalog.DisplayNameOf(CategoryId.Temporary));
    }
}