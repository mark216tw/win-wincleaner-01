#nullable enable
using System.Globalization;
using System.Resources;

namespace Com.WinCleaner.Strings;

public static class Resources
{
    private static ResourceManager? _resourceManager;

    public static ResourceManager ResourceManager =>
        _resourceManager ??= new ResourceManager("Com.WinCleaner.Strings.Resources", typeof(Resources).Assembly);

    public static CultureInfo? Culture { get; set; }

    private static string Get(string name) =>
        ResourceManager.GetString(name, Culture) ?? name;

    public static string AppTitle => Get(nameof(AppTitle));
    public static string AppSubtitle => Get(nameof(AppSubtitle));
    public static string NavOverview => Get(nameof(NavOverview));
    public static string NavSystemCleaner => Get(nameof(NavSystemCleaner));
    public static string NavBrowserCleaner => Get(nameof(NavBrowserCleaner));
    public static string NavSmartAnalyzer => Get(nameof(NavSmartAnalyzer));
    public static string NavCustomScan => Get(nameof(NavCustomScan));
    public static string NavDiskAnalyzer => Get(nameof(NavDiskAnalyzer));
    public static string NavQuarantine => Get(nameof(NavQuarantine));
    public static string NavSettings => Get(nameof(NavSettings));
    public static string NavAbout => Get(nameof(NavAbout));
    public static string ThemeModeSystem => Get(nameof(ThemeModeSystem));
    public static string ThemeModeLight => Get(nameof(ThemeModeLight));
    public static string ThemeModeDark => Get(nameof(ThemeModeDark));
    public static string AccentWarmEyeCare => Get(nameof(AccentWarmEyeCare));
    public static string AccentClassicBlue => Get(nameof(AccentClassicBlue));
    public static string AccentForestGreen => Get(nameof(AccentForestGreen));
    public static string AccentDuskPurple => Get(nameof(AccentDuskPurple));
    public static string AccentNeutralGray => Get(nameof(AccentNeutralGray));
    public static string AccentCoralRed => Get(nameof(AccentCoralRed));
    public static string AccentSunsetOrange => Get(nameof(AccentSunsetOrange));
    public static string AccentOceanTeal => Get(nameof(AccentOceanTeal));
    public static string AccentSakuraPink => Get(nameof(AccentSakuraPink));
    public static string AccentMidnightIndigo => Get(nameof(AccentMidnightIndigo));
    public static string ElevationBadge => Get(nameof(ElevationBadge));
    public static string ElevationBadgeAdmin => Get(nameof(ElevationBadgeAdmin));
    public static string RestartAsAdmin => Get(nameof(RestartAsAdmin));
    public static string OverviewSubtitle => Get(nameof(OverviewSubtitle));
    public static string QuickScan => Get(nameof(QuickScan));
    public static string RefreshDrives => Get(nameof(RefreshDrives));
    public static string QuarantineReminderTitle => Get(nameof(QuarantineReminderTitle));
    public static string SettingsTitle => Get(nameof(SettingsTitle));
    public static string SettingsAppearance => Get(nameof(SettingsAppearance));
    public static string SettingsDisplayMode => Get(nameof(SettingsDisplayMode));
    public static string SettingsColorTheme => Get(nameof(SettingsColorTheme));
    public static string SettingsStartAsAdmin => Get(nameof(SettingsStartAsAdmin));
    public static string SettingsStartAsAdminHint => Get(nameof(SettingsStartAsAdminHint));
    public static string SettingsCleanupDefaults => Get(nameof(SettingsCleanupDefaults));
    public static string SettingsDeleteStrategy => Get(nameof(SettingsDeleteStrategy));
    public static string SettingsQuarantineDays => Get(nameof(SettingsQuarantineDays));
    public static string SettingsSmartThresholds => Get(nameof(SettingsSmartThresholds));
    public static string SettingsLargeFileMb => Get(nameof(SettingsLargeFileMb));
    public static string SettingsStaleDays => Get(nameof(SettingsStaleDays));
    public static string DeleteRecycleBin => Get(nameof(DeleteRecycleBin));
    public static string DeleteQuarantine => Get(nameof(DeleteQuarantine));
    public static string DeletePermanent => Get(nameof(DeletePermanent));
    public static string AboutTitle => Get(nameof(AboutTitle));
    public static string AboutPrivacy => Get(nameof(AboutPrivacy));
    public static string AboutFeaturesTitle => Get(nameof(AboutFeaturesTitle));
    public static string AboutFeatures => Get(nameof(AboutFeatures));
    public static string PlaceholderPhaseNote => Get(nameof(PlaceholderPhaseNote));
    public static string Loading => Get(nameof(Loading));
    public static string EmptyDrives => Get(nameof(EmptyDrives));
}
