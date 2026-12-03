using WoollyDesk.Domain.Categories;
using Xunit;

namespace WoollyDesk.Domain.Tests;

public sealed class CategoryCatalogTests
{
    [Theory]
    [InlineData("学习 / 课程", "study")]
    [InlineData("学习", "study")]
    [InlineData("study", "study")]
    [InlineData("folder_study.ico", "study")]
    [InlineData("Study", "study")]
    [InlineData("工作 / 项目", "project")]
    [InlineData("图片 / 设计素材", "art")]
    [InlineData("下载 / 收藏", "collection")]
    [InlineData("临时 / 待整理", "temporary")]
    [InlineData("视频", "video")]
    public void TryParse_RecognizesChineseKeysAndResourceNames(string value, string expectedKey)
    {
        Assert.True(CategoryCatalog.TryParse(value, out var category));
        Assert.Equal(new CategoryId(expectedKey), category);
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

    [Fact]
    public void CustomCategory_RoundTripsAndCanBeReset()
    {
        try
        {
            CategoryCatalog.SetCustomCategories(
            [
                new CustomCategoryDefinition("travel", "旅行 / 相册", ["旅行", "照片", "trip"]),
            ]);

            Assert.Equal(CategoryCatalog.BuiltInCount + 1, CategoryCatalog.Count);
            Assert.True(CategoryCatalog.TryParse("旅行", out var parsed));
            Assert.Equal("travel", parsed.Key);
            Assert.True(CategoryCatalog.TryParse("folder_travel.ico", out parsed));
            Assert.Equal("旅行 / 相册", CategoryCatalog.DisplayNameOf(parsed));
            Assert.False(CategoryCatalog.Find(parsed)?.IsBuiltIn ?? true);
        }
        finally
        {
            CategoryCatalog.SetCustomCategories(null);
        }

        Assert.Equal(CategoryCatalog.BuiltInCount, CategoryCatalog.Count);
        Assert.False(CategoryCatalog.TryParse("旅行", out _));
    }

    [Fact]
    public void CustomCategory_RejectsReservedAndInvalidKeys()
    {
        try
        {
            CategoryCatalog.SetCustomCategories(
            [
                new CustomCategoryDefinition("study", "重复", []),
                new CustomCategoryDefinition("Invalid Key", "非法", []),
                new CustomCategoryDefinition("../escape", "越界", []),
                new CustomCategoryDefinition("valid-key", "合法", []),
            ]);

            Assert.Equal(CategoryCatalog.BuiltInCount + 1, CategoryCatalog.Count);
            Assert.True(CategoryCatalog.TryParse("valid-key", out var parsed));
            Assert.Equal("valid-key", parsed.Key);
        }
        finally
        {
            CategoryCatalog.SetCustomCategories(null);
        }
    }
}