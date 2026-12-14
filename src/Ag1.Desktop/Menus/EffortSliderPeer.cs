using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Ag1.Desktop.Menus;

/// <summary>
/// What UI Automation reads of the <see cref="EffortSlider"/> (v11, stage D): a slider whose range is its stops, from 0, moved one
/// stop at a time, and whose value text is the stop's name, "Extra high", as a screen reader says it. Setting either value moves it
/// and settles on the stop, as a key does.
/// </summary>
internal sealed class EffortSliderPeer : FrameworkElementAutomationPeer, IRangeValueProvider, IValueProvider
{
    private readonly EffortSlider _slider;

    public EffortSliderPeer(EffortSlider owner)
        : base(owner)
    {
        _slider = owner;
    }

    public bool IsReadOnly => !_slider.IsEnabled;

    public double LargeChange => 1;

    public double Maximum => Math.Max(0, _slider.Names.Count - 1);

    public double Minimum => 0;

    public double SmallChange => 1;

    double IRangeValueProvider.Value => _slider.Index;

    string IValueProvider.Value => _slider.ValueText;

    public void SetValue(double value) => _slider.MoveTo((int)Math.Round(value, MidpointRounding.AwayFromZero), commit: true);

    public void SetValue(string value)
    {
        int index = _slider.Names.ToList().FindIndex(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            _slider.MoveTo(index, commit: true);
        }
    }

    /// <summary>Tells UI Automation the slider moved.</summary>
    public void Changed(int before, int after, string beforeText, string afterText)
    {
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, (double)before, (double)after);
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, beforeText, afterText);
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override string GetClassNameCore() => nameof(EffortSlider);

    protected override bool IsKeyboardFocusableCore() => true;

    protected override object? GetPatternCore(PatternInterface patternInterface) =>
        patternInterface is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPatternCore(patternInterface);
}
