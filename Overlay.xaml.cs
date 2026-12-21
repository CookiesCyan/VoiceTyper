using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VoiceTyper;

enum Status { Listening, Working, Done, Info, Error }

// Small status bar at the bottom of the screen. It never takes focus from the app being typed into.
partial class Overlay : Window
{
    const int Reach = 10; // bars on each side of the middle one
    const int NoSoundMs = 3000;

    readonly Rectangle[] bars = new Rectangle[Reach * 2 + 1];
    readonly float[] levels = new float[Reach + 1]; // newest first, drawn from the middle outwards
    readonly DispatcherTimer hideTimer = new();
    readonly Stopwatch clock = new();
    Status? current;
    bool heard;
    string hint = "";

    public Overlay()
    {
        InitializeComponent();
        for (var i = 0; i < bars.Length; i++)
        {
            var distance = Math.Abs(i - Reach);
            bars[i] = new Rectangle
            {
                Width = 3, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(1.5, 0, 1.5, 0),
                VerticalAlignment = VerticalAlignment.Center, Fill = Brush("#FF6B6E"), Opacity = 1 - distance * 0.065,
            };
            Wave.Children.Add(bars[i]);
        }
        hideTimer.Tick += (_, _) => FadeOut();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeClickThrough(new WindowInteropHelper(this).Handle);
    }

    static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    public void ShowStatus(Status status, string message, string detail = "", int hideAfterMs = 0)
    {
        hideTimer.Stop();
        Message.Text = message;
        SetDetail(detail);
        if (status != current) Enter(status);
        hint = detail;

        if (hideAfterMs <= 0) return;
        hideTimer.Interval = TimeSpan.FromMilliseconds(hideAfterMs);
        hideTimer.Start();
    }

    public void PushLevel(float level)
    {
        Array.Copy(levels, 0, levels, 1, Reach);
        levels[0] = level;
        if (level > Recorder.SpeechLevel) heard = true;
    }

    void SetDetail(string text)
    {
        Detail.Text = text;
        Detail.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    void Enter(Status status)
    {
        var wasHidden = current is null;
        current = status;
        var listening = status == Status.Listening;
        var working = status == Status.Working;

        var (color, glyph) = status switch
        {
            Status.Listening => ("#E5484D", "\uE720"),
            Status.Working => ("#3B82D9", ""),
            Status.Done => ("#2E9E6B", "\uE73E"),
            Status.Error => ("#C9741A", "\uE7BA"),
            _ => ("#4B5B57", "\uE946"),
        };
        Disc.Fill = Halo.Fill = Brush(color);
        Glyph.Text = glyph;
        Wave.Visibility = Clock.Visibility = listening ? Visibility.Visible : Visibility.Collapsed;
        Spinner.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        Spin.BeginAnimation(RotateTransform.AngleProperty,
            working ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever } : null);

        CompositionTarget.Rendering -= DrawListening;
        Halo.Opacity = 0;
        if (listening)
        {
            Array.Clear(levels);
            heard = false;
            clock.Restart();
            CompositionTarget.Rendering += DrawListening;
        }

        if (wasHidden) FadeIn();
    }

    void DrawListening(object? sender, EventArgs e)
    {
        for (var i = 0; i < bars.Length; i++)
        {
            var distance = Math.Abs(i - Reach);
            // Square root, so normal speech is clearly visible and not only shouting.
            var target = 3 + Math.Min(1, Math.Sqrt(levels[distance]) * 1.3) * 33 * (1 - distance * 0.05);
            bars[i].Height += (target - bars[i].Height) * 0.3;
        }
        var loud = Math.Min(1, Math.Sqrt(levels[0]) * 1.3);
        HaloScale.ScaleX = HaloScale.ScaleY += (1 + loud * 0.3 - HaloScale.ScaleX) * 0.2;
        Halo.Opacity = 0.35;

        Clock.Text = clock.Elapsed.ToString(@"m\:ss");
        var detail = heard || clock.ElapsedMilliseconds < NoSoundMs ? hint : "No sound yet. Check your microphone.";
        if (Detail.Text != detail) SetDetail(detail);
    }

    void FadeIn()
    {
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var scale = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width / SystemParameters.PrimaryScreenWidth;
        Left = area.Left / scale + (area.Width / scale - Width) / 2;
        Top = area.Bottom / scale - Height - 8;
        Show();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(180);
        Pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, time) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, time) { EasingFunction = ease });
    }

    void FadeOut()
    {
        hideTimer.Stop();
        current = null;
        CompositionTarget.Rendering -= DrawListening;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (current is not null) return; // shown again while fading
            Spin.BeginAnimation(RotateTransform.AngleProperty, null);
            Hide();
        };
        Pill.BeginAnimation(OpacityProperty, fade);
    }
}
