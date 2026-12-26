using Com.WinCleaner.Strings;

namespace Com.WinCleaner.ViewModels;

public sealed class PlaceholderViewModel(string title, string description)
{
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string Note { get; } = Resources.PlaceholderPhaseNote;
}
