using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Goatload.Core.Private;

namespace Goatload.App;

/// <summary>Asks for the PIN and unlocks the private section. Shows nothing about what is behind the lock.</summary>
public partial class PinWindow : Window
{
    private readonly PrivateLock _lock;
    private bool _busy, _ok;

    private PinWindow(PrivateLock privateLock)
    {
        _lock = privateLock;
        InitializeComponent();
        WindowLook.Attach(this);
        DigitsOnly(PinBox);
        Loaded += (_, _) => PinBox.Focus();
        Closing += (_, e) => e.Cancel = _busy; // the lock must not open behind a closed prompt
        Closed += (_, _) => PinBox.Clear();
    }

    /// <summary>Modal over <paramref name="owner"/>; true when the right PIN unlocked the lock.</summary>
    public static bool Unlock(Window owner, PrivateLock privateLock)
    {
        var w = new PinWindow(privateLock);
        if (owner.IsLoaded) w.Owner = owner;
        w.ShowDialog();
        return w._ok;
    }

    /// <summary>Digits only, typed or pasted (space skips PreviewTextInput, so it is blocked on key down).</summary>
    public static void DigitsOnly(PasswordBox pb)
    {
        static bool AllDigits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);
        pb.PreviewTextInput += (_, e) => e.Handled = !AllDigits(e.Text);
        pb.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) e.Handled = true; };
        DataObject.AddPastingHandler(pb, (_, e) =>
        {
            if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string s || !AllDigits(s)) e.CancelCommand();
        });
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        PinBox.IsEnabled = false;
        var ok = await _lock.TryUnlockAsync(PinBox.Password);
        _busy = false;
        PinBox.IsEnabled = true;
        if (ok) { _ok = true; Close(); return; }
        PinBox.Clear();
        ErrorText.Visibility = Visibility.Visible;
        PinBox.Focus();
        Shake();
    }

    private void Shake()
    {
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var (x, ms) in new[] { (-9.0, 45), (8.0, 105), (-6.0, 165), (4.0, 225), (-2.0, 275), (0.0, 320) })
            a.KeyFrames.Add(new EasingDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        Nudge.BeginAnimation(TranslateTransform.XProperty, a);
    }
}
