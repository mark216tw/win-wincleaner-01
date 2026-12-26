namespace Com.WinCleaner.ViewModels;

public sealed record OptionItem<T>(T Value, string Label, string? SwatchHex = null);
