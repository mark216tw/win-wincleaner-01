namespace Com.WinCleaner.Models;

public sealed class NavItem
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string IconGlyph { get; init; }

    // 螢幕閱讀器以 ToString() 朗讀清單列
    public override string ToString() => Title;
}
