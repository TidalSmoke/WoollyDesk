using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Domain.Abstractions;

/// <summary>用户自定义分类的本地持久化；只读写应用私有配置，不接触桌面。</summary>
public interface ICustomCategoryStore
{
    Task<IReadOnlyList<CustomCategoryDefinition>> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(
        IReadOnlyList<CustomCategoryDefinition> definitions,
        CancellationToken cancellationToken = default);
}