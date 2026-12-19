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
    private bool _busy, _ok, _resetting;

    private PinWindow(PrivateLock privateLock)
    {
        _lock = privateLock;
        InitializeComponent();
        WindowLook.Attach(this);
        DigitsOnly(PinBox);
        DigitsOnly(PinAgainBox);
        Loaded += (_, _) => PinBox.Focus();
        Closing += (_, e) => e.Cancel = _busy; // the lock must not open behind a closed prompt
        Closed += (_, _) => PinBox.Clear();
    }

    /// <summary>Modal over <paramref name="owner"/>; true when the right PIN unlocked the lock.</summary>
    public static bool Unlock(Window? owner, PrivateLock privateLock)
    {
        var w = new PinWindow(privateLock);
        if (owner?.IsLoaded == true) w.Owner = owner;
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

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        var pick = GoatDialog.Ask(this, "Forgot PIN?",
            "Reset the PIN? Every private download is removed from Goatload. The files stay in your private folder.", null,
            new Choice("Cancel", IsDefault: true, IsCancel: true), new Choice("Reset PIN", ChoiceLook.Danger));
        if (pick != 1) return;
        _resetting = true;
        Intro.Text = "Pick a new PIN, 4 to 8 digits.";
        PinLabel.Text = "New";
        AgainRow.Visibility = Visibility.Visible;
        ForgotButton.Visibility = Visibility.Collapsed;
        GoButton.Content = "Set PIN";
        ErrorText.Visibility = Visibility.Hidden;
        PinBox.Clear();
        PinBox.Focus();
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_resetting) { await ResetAsync(); return; }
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

    /// <summary>Forgets every private download, sets the new PIN and unlocks with it.</summary>
    private async Task ResetAsync()
    {
        var pin = PinBox.Password;
        if (!PinHash.IsValidPin(pin)) { ShowError("The PIN is 4 to 8 digits."); return; }
        if (pin != PinAgainBox.Password) { ShowError("The two PINs don't match."); return; }
        var app = App.Current;
        _busy = true;
        IsEnabled = false;
        try
        {
            await app.Manager.ForgetPrivateAsync();
            await app.ResetPrivatePinAsync(pin);
            _ok = await _lock.TryUnlockAsync(pin);
        }
        catch (Exception)
        {
            _busy = false;
            IsEnabled = true;
            GoatDialog.Problem(this, "Couldn't reset the PIN", "Something went wrong while resetting. Try again.");
            return;
        }
        _busy = false;
        PinBox.Clear();
        PinAgainBox.Clear();
        Close();
    }

    private void Shake()
    {
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var (x, ms) in new[] { (-9.0, 45), (8.0, 105), (-6.0, 165), (4.0, 225), (-2.0, 275), (0.0, 320) })
            a.KeyFrames.Add(new EasingDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        Nudge.BeginAnimation(TranslateTransform.XProperty, a);
    }
}
