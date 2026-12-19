using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ESeriesWiring.Services;

namespace ESeriesWiring.Controls;

/// <summary>Plays a film of ISTA, with pause and a time bar. It starts by itself as soon as it has a file.</summary>
public partial class VideoView : UserControl
{
    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(nameof(File), typeof(string), typeof(VideoView),
        new PropertyMetadata(null, (d, _) => ((VideoView)d).Open()));

    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(200) };
    bool isPlaying, isFollowing;

    public VideoView()
    {
        InitializeComponent();
        clock.Tick += (_, _) => ShowTime();
    }

    public string? File
    {
        get => (string?)GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    void Open()
    {
        clock.Stop();
        Controls.IsEnabled = false;
        Failure.Visibility = Visibility.Collapsed;
        if (File == null)
        {
            // Lets go of the file, so that it can be deleted
            Player.Close();
            Player.Source = null;
            SetPlaying(false);
            return;
        }
        Player.Source = new Uri(File);
        Play();
    }

    void Play()
    {
        Player.Play();
        SetPlaying(true);
        clock.Start();
    }

    void SetPlaying(bool value)
    {
        isPlaying = value;
        PlayGlyph.Text = value ? "\uE769" : "\uE768";
    }

    public void PlayPause()
    {
        if (!Controls.IsEnabled)
            return;
        if (!isPlaying)
        {
            if (Player.NaturalDuration.HasTimeSpan && Player.Position >= Player.NaturalDuration.TimeSpan)
                Player.Position = TimeSpan.Zero;
            Play();
            return;
        }
        Player.Pause();
        SetPlaying(false);
        clock.Stop();
        ShowTime();
    }

    void OnOpened(object sender, RoutedEventArgs e)
    {
        Controls.IsEnabled = true;
        Position.Maximum = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        Position.SmallChange = 1;
        Position.LargeChange = 5;
        ShowTime();
    }

    void OnEnded(object sender, RoutedEventArgs e)
    {
        Player.Pause();
        SetPlaying(false);
        clock.Stop();
        ShowTime();
    }

    void OnFailed(object sender, ExceptionRoutedEventArgs e)
    {
        Log.Error($"{File} cannot be played", e.ErrorException);
        clock.Stop();
        SetPlaying(false);
        Failure.Visibility = Visibility.Visible;
    }

    void ShowTime()
    {
        isFollowing = true;
        Position.Value = Player.Position.TotalSeconds;
        isFollowing = false;
        Time.Text = $"{Text(Player.Position)} / {Text(TimeSpan.FromSeconds(Position.Maximum))}";

        static string Text(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    void OnPositionChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (isFollowing)
            return;
        Player.Position = TimeSpan.FromSeconds(e.NewValue);
        ShowTime();
    }

    void OnPlayPause(object sender, RoutedEventArgs e) => PlayPause();

    void OnPictureClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        PlayPause();
    }

    void OnOpenOutside(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File != null)
                Process.Start(new ProcessStartInfo(File) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            Log.Error($"No program for {File}", ex);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Space or Key.Left or Key.Right) || !Controls.IsEnabled || e.OriginalSource is Slider or Button)
            return;
        e.Handled = true;
        if (e.Key == Key.Space)
            PlayPause();
        else
            Position.Value += e.Key == Key.Left ? -5 : 5;
    }
}
