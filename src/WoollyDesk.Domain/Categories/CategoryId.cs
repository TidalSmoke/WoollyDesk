namespace WoollyDesk.Domain.Categories;

/// <summary>
/// 稳定分类标识。内置分类使用固定 key；用户自定义分类复用同一类型，
/// 因此主题、数据库与界面无需区分“内置/自定义”。
/// </summary>
public readonly record struct CategoryId
{
    public CategoryId(string key)
    {
        Key = (key ?? string.Empty).Trim().ToLowerInvariant();
    }

    public string Key { get; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Key);

    public static CategoryId Study => new("study");

    public static CategoryId Project => new("project");

    public static CategoryId Games => new("games");

    public static CategoryId Tools => new("tools");

    public static CategoryId Documents => new("documents");

    public static CategoryId Art => new("art");

    public static CategoryId Music => new("music");

    public static CategoryId Video => new("video");

    public static CategoryId Collection => new("collection");

    public static CategoryId Temporary => new("temporary");

    public override string ToString() => Key;
}