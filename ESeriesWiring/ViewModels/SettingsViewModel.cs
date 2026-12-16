using System.Windows.Input;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

public sealed class SettingsViewModel : PageViewModel
{
    public SettingsViewModel() : base("Nav.Settings")
    {
        OpenDataFolderCommand = new RelayCommand(() => MainViewModel.OpenFolder(AppInfo.DataFolder));
        Loc.Instance.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsHungarian));
        };
    }

    /// <summary>The library and reading in, a part of this page.</summary>
    public LibraryViewModel Library { get; } = new();

    public override void OnNavigatedTo() => Library.OnNavigatedTo();

    public static void SetLanguage(AppLanguage language)
    {
        AppSettings.Current.Language = language;
        AppSettings.Save();
        Loc.Instance.SetLanguage(language);
    }

    public bool IsEnglish
    {
        get => Loc.Instance.Language == AppLanguage.English;
        set { if (value) SetLanguage(AppLanguage.English); }
    }

    public bool IsHungarian
    {
        get => Loc.Instance.Language == AppLanguage.Hungarian;
        set { if (value) SetLanguage(AppLanguage.Hungarian); }
    }

    public bool ThemeSystem
    {
        get => AppSettings.Current.Theme == ThemeChoice.System;
        set { if (value) SetTheme(ThemeChoice.System); }
    }

    public bool ThemeLight
    {
        get => AppSettings.Current.Theme == ThemeChoice.Light;
        set { if (value) SetTheme(ThemeChoice.Light); }
    }

    public bool ThemeDark
    {
        get => AppSettings.Current.Theme == ThemeChoice.Dark;
        set { if (value) SetTheme(ThemeChoice.Dark); }
    }

    public bool WireColours
    {
        get => AppSettings.Current.WireColours;
        set
        {
            AppSettings.Current.WireColours = value;
            AppSettings.Save();
            OnPropertyChanged();
        }
    }

    public bool PaintWires
    {
        get => AppSettings.Current.PaintWires;
        set
        {
            AppSettings.Current.PaintWires = value;
            AppSettings.Save();
            OnPropertyChanged();
        }
    }

    public bool LightDiagrams
    {
        get => AppSettings.Current.LightDiagrams;
        set
        {
            AppSettings.Current.LightDiagrams = value;
            AppSettings.Save();
            OnPropertyChanged();
        }
    }

    public string DataFolder => AppInfo.DataFolder;

    public ICommand OpenDataFolderCommand { get; }

    void SetTheme(ThemeChoice theme)
    {
        AppSettings.Current.Theme = theme;
        AppSettings.Save();
        App.ApplyTheme(theme);
        OnPropertyChanged(nameof(ThemeSystem));
        OnPropertyChanged(nameof(ThemeLight));
        OnPropertyChanged(nameof(ThemeDark));
    }
}
