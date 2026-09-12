using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace CatModManager.Theme;

/// <summary>
/// A modal question with a body and a row of answers, built the same way everywhere.
///
/// <typeparamref name="T"/> is what each answer is worth to the caller — a bool, an enum. Closing
/// the window without answering gives <c>null</c>, which is not the same as declining: a caller that
/// treats them alike says so by coalescing.
///
/// It is a value type so that <c>null</c> can only mean "no answer". An unconstrained <c>T?</c> is
/// <c>default(T)</c> for a struct, which would make the unanswered dialog indistinguishable from one
/// answered with the first enum member.
///
/// The body is the caller's; everything around it — size, colours, where the buttons sit and in
/// which order — belongs here, so no dialog has to decide it again.
/// </summary>
/// <example>
/// <code>
/// bool? register = await new CmmDialog&lt;bool&gt;("Register nxm:// protocol", body)
///     .Choice("Not now", false)
///     .Primary("Register", true)
///     .ShowAsync(parent);
/// </code>
/// </example>
public sealed class CmmDialog<T> where T : struct
{
    private readonly string  _title;
    private readonly Control _body;
    private readonly List<(string Label, CmmButtonKind Kind, T Value)> _choices = new();

    private double  _width  = 420;
    private double? _height;

    public CmmDialog(string title, Control body)
    {
        _title = title;
        _body  = body;
    }

    /// <summary>An ordinary answer. They appear left to right in the order they are added.</summary>
    public CmmDialog<T> Choice(string label, T value)
    {
        _choices.Add((label, CmmButtonKind.Outline, value));
        return this;
    }

    /// <summary>The answer the dialog exists to get. Belongs last, where the eye lands.</summary>
    public CmmDialog<T> Primary(string label, T value)
    {
        _choices.Add((label, CmmButtonKind.Primary, value));
        return this;
    }

    /// <summary>An answer that is destructive and hard to undo.</summary>
    public CmmDialog<T> Danger(string label, T value)
    {
        _choices.Add((label, CmmButtonKind.Danger, value));
        return this;
    }

    /// <summary>
    /// Overrides the default width. A fixed height also makes the body scroll rather than grow: use
    /// it when the body is a list, and leave it alone when the body is a sentence.
    /// </summary>
    public CmmDialog<T> Size(double width, double? height = null)
    {
        _width  = width;
        _height = height;
        return this;
    }

    /// <summary>
    /// Shows the dialog and waits for an answer. Null when the window was closed without one.
    /// </summary>
    public async Task<T?> ShowAsync(Window owner)
    {
        var answered = new TaskCompletionSource<T?>();
        var window   = Build(answered);

        window.Closed += (_, _) => answered.TrySetResult(default);
        await window.ShowDialog(owner);

        return await answered.Task;
    }

    private Window Build(TaskCompletionSource<T?> answered)
    {
        var window = new Window
        {
            Title                 = _title,
            Width                 = _width,
            CanResize             = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background            = CmmPalette.Brushes.SidebarBg,
            Foreground            = CmmPalette.Brushes.TextPrimary,
        };

        if (_height is { } height) window.Height        = height;
        else                       window.SizeToContent = SizeToContent.Height;

        var buttons = new StackPanel
        {
            Orientation         = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing             = 8,
            Margin              = new Thickness(0, 16, 0, 0),
        };

        foreach (var (label, kind, value) in _choices)
        {
            buttons.Children.Add(CmmControls.Button(label, () =>
            {
                answered.TrySetResult(value);
                window.Close();
            }, kind));
        }

        // The body stretches and the buttons do not, so a list body scrolls instead of pushing the
        // answers off the bottom of a fixed-height window.
        var grid = new Grid
        {
            Margin           = new Thickness(24),
            RowDefinitions   = new RowDefinitions("*,Auto"),
        };
        grid.Children.Add(_body);
        grid.Children.Add(buttons);
        Grid.SetRow(_body, 0);
        Grid.SetRow(buttons, 1);

        window.Content = grid;
        return window;
    }
}
