using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using SpaceDeck.Core.Accessibility;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Tells a screen reader when a text changes while the keyboard is elsewhere: "Saved.", an error, a warning.
/// <c>c:LiveRegion.Says="Polite"</c> on a TextBlock is all it takes; AutomationProperties.LiveSetting alone is silent, because
/// WPF never raises the event. "Assertive" is for the answer to what the user just did. When a change is worth telling is
/// decided by <see cref="SpokenChanges"/>: never a mere number. In a control's template use <see cref="LiveText"/>.
/// </summary>
public static class LiveRegion
{
    public static readonly DependencyProperty SaysProperty = DependencyProperty.RegisterAttached(
        "Says", typeof(AutomationLiveSetting), typeof(LiveRegion), new PropertyMetadata(AutomationLiveSetting.Off, OnSaysChanged));

    private static readonly DependencyProperty WatcherProperty = DependencyProperty.RegisterAttached(
        "Watcher", typeof(Watcher), typeof(LiveRegion), new PropertyMetadata(null));

    /// <summary>Follows the TextBlock's own Text.</summary>
    private static readonly DependencyProperty HeardProperty = DependencyProperty.RegisterAttached(
        "Heard", typeof(string), typeof(LiveRegion), new PropertyMetadata(null, (d, _) => ((Watcher?)d.GetValue(WatcherProperty))?.Changed()));

    /// <summary>For tests: a text was announced.</summary>
    internal static event Action<TextBlock>? Said;

    public static AutomationLiveSetting GetSays(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (AutomationLiveSetting)element.GetValue(SaysProperty);
    }

    public static void SetSays(DependencyObject element, AutomationLiveSetting value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(SaysProperty, value);
    }

    private static void OnSaysChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text)
        {
            return;
        }

        AutomationProperties.SetLiveSetting(text, (AutomationLiveSetting)e.NewValue);
        if (text.GetValue(WatcherProperty) is null)
        {
            text.SetValue(WatcherProperty, new Watcher(text));
            text.SetBinding(HeardProperty, new Binding(nameof(TextBlock.Text)) { Source = text, Mode = BindingMode.OneWay });
        }
    }

    private sealed class Watcher
    {
        private readonly TextBlock _text;
        private readonly SpokenChanges _changes = new();
        private readonly DispatcherTimer _later;
        private bool _isOpen;
        private bool _isQueued;

        public Watcher(TextBlock text)
        {
            _text = text;
            _later = new DispatcherTimer(DispatcherPriority.Background, text.Dispatcher);
            _later.Tick += (_, _) => Look();
            text.Loaded += (_, _) => Open();
            text.Unloaded += (_, _) =>
            {
                _isOpen = false;
                _later.Stop();
            };
            text.IsVisibleChanged += (_, _) => Changed();
            if (text.IsLoaded)
            {
                Open();
            }
        }

        private string Shown => _text.IsVisible ? _text.Text : "";

        /// <summary>After the pass that made the change: a text and its visibility often change one after the other.</summary>
        public void Changed()
        {
            if (_isOpen && !_isQueued)
            {
                _isQueued = true;
                _text.Dispatcher.BeginInvoke(DispatcherPriority.Background, Look);
            }
        }

        private void Open()
        {
            _isOpen = true;
            _changes.Start(Shown);
        }

        private void Look()
        {
            _isQueued = false;
            _later.Stop();

            // In a closed or minimized-to-tray window everything is invisible: that is no change of the text.
            if (!_isOpen || GetSays(_text) == AutomationLiveSetting.Off || PresentationSource.FromVisual(_text)?.RootVisual is not UIElement { IsVisible: true })
            {
                return;
            }

            var wait = _changes.Next(Shown, TimeSpan.FromMilliseconds(Environment.TickCount64), GetSays(_text) == AutomationLiveSetting.Assertive);
            if (wait is not { } time)
            {
                return;
            }

            if (time > TimeSpan.Zero)
            {
                _later.Interval = time;
                _later.Start();
                return;
            }

            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                (UIElementAutomationPeer.FromElement(_text) ?? UIElementAutomationPeer.CreatePeerForElement(_text))
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }

            Said?.Invoke(_text);
        }
    }
}

/// <summary>A TextBlock for a control's template whose words a screen reader finds: WPF hides a plain one there, as part of the control.</summary>
public sealed class LiveText : TextBlock
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(LiveText owner) : TextBlockAutomationPeer(owner)
    {
        private bool HasWords => Owner is LiveText { IsVisible: true, Text.Length: > 0 };

        protected override bool IsControlElementCore() => HasWords;

        protected override bool IsContentElementCore() => HasWords;
    }
}
