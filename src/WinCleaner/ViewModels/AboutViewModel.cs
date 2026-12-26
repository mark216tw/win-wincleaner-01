using System.Reflection;
using Com.WinCleaner.Strings;

namespace Com.WinCleaner.ViewModels;

public sealed class AboutViewModel
{
    public AboutViewModel()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var fileVersion = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;

        Version = infoVersion?.Split('+')[0] ?? assembly.GetName().Version?.ToString() ?? "0.1.0";
        FileVersion = fileVersion ?? "0.1.0.0";
        Copyright = copyright ?? "Copyright © 2026 WinCleaner";
        FeaturesTitle = Resources.AboutFeaturesTitle;
        FeaturesDescription = Resources.AboutFeatures;
        PrivacyStatement = Resources.AboutPrivacy;
    }

    public string AppTitle => Resources.AppTitle;
    public string AppSubtitle => Resources.AppSubtitle;
    public string Version { get; }
    public string FileVersion { get; }
    public string Copyright { get; }
    public string FeaturesTitle { get; }
    public string FeaturesDescription { get; }
    public string PrivacyStatement { get; }
}
