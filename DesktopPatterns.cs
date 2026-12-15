using System.Windows.Automation;

namespace LocDex;

// UIA adapter: reports and performs only the actions a desktop element supports right now.
// Callers own approvals, identity validation, thread affinity and cancellation; no global input is used.
internal static class DesktopPatterns
{
    internal static string[] Actions(AutomationElement e)
    {
        var acts = new List<string>();
        if (Blocked(e)) return [];
        if (Try<InvokePattern>(e, InvokePattern.Pattern) is not null) acts.Add("invoke");
        if (Try<TogglePattern>(e, TogglePattern.Pattern) is not null) acts.Add("toggle");
        var pick = Try<SelectionItemPattern>(e, SelectionItemPattern.Pattern);
        if (pick is not null && !pick.Current.IsSelected) acts.Add("select");
        var box = Try<ValuePattern>(e, ValuePattern.Pattern);
        if (box is not null && !box.Current.IsReadOnly) acts.Add("set_value");
        var drop = Try<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern);
        if (drop is not null)
        {
            if (drop.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) acts.Add("expand");
            if (drop.Current.ExpandCollapseState is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded) acts.Add("collapse");
        }
        var pane = Try<ScrollPattern>(e, ScrollPattern.Pattern);
        if (pane is not null && pane.Current.VerticallyScrollable)
        {
            var y = pane.Current.VerticalScrollPercent;
            if (y is NoScroll or > 0) acts.Add("scroll_up");
            if (y is NoScroll or < 100) acts.Add("scroll_down");
        }
        return [.. acts];
    }

    internal static void Apply(AutomationElement e,string action,string text)
    {
        if (e is null || string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("A desktop element and a supported action are required.");
        if (Blocked(e))
            throw new InvalidOperationException("The desktop element is disabled or hides its text, so no action is available.");
        switch (action)
        {
            case "invoke": Req<InvokePattern>(e, InvokePattern.Pattern, action).Invoke(); break;
            case "toggle": Req<TogglePattern>(e, TogglePattern.Pattern, action).Toggle(); break;
            case "select": { var p = Req<SelectionItemPattern>(e, SelectionItemPattern.Pattern, action); if (p.Current.IsSelected) throw Unavailable(action); p.Select(); break; }
            case "set_value": { var p = Req<ValuePattern>(e, ValuePattern.Pattern, action); if (p.Current.IsReadOnly) throw Unavailable(action); p.SetValue(text ?? string.Empty); break; }
            case "expand": { var p = Req<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern, action); if (p.Current.ExpandCollapseState != ExpandCollapseState.Collapsed) throw Unavailable(action); p.Expand(); break; }
            case "collapse": { var p = Req<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern, action); if (p.Current.ExpandCollapseState is not (ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded)) throw Unavailable(action); p.Collapse(); break; }
            case "scroll_up":
            case "scroll_down":
            {
                var p = Req<ScrollPattern>(e, ScrollPattern.Pattern, action);
                if (!p.Current.VerticallyScrollable) throw Unavailable(action);
                var y = p.Current.VerticalScrollPercent;
                if (action == "scroll_up" ? y is not NoScroll and <= 0 : y is not NoScroll and >= 100) throw Unavailable(action);
                p.Scroll(ScrollAmount.NoAmount, action == "scroll_up" ? ScrollAmount.SmallDecrement : ScrollAmount.SmallIncrement);
                break;
            }
            default: throw new ArgumentException($"Unsupported desktop action '{action}'.");
        }
    }

    static T? Try<T>(AutomationElement e, AutomationPattern pattern) where T : class =>
        e.TryGetCurrentPattern(pattern, out var found) ? found as T : null;

    static T Req<T>(AutomationElement e, AutomationPattern pattern, string action) where T : class =>
        Try<T>(e, pattern) ?? throw Unavailable(action);

    static InvalidOperationException Unavailable(string action) =>
        new($"The desktop element does not currently support '{action}'.");

    static bool Blocked(AutomationElement e) =>
        e is null || e.Current.IsEnabled != true ||
        Equals(e.GetCurrentPropertyValue(AutomationElementIdentifiers.IsPasswordProperty), true) ||
        (e.Current.LocalizedControlType ?? string.Empty).Contains("password", StringComparison.OrdinalIgnoreCase);

    const double NoScroll = -1;
}
