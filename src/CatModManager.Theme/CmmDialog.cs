using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace CatModManager.Theme;

/// <summary>
/// A modal question with a body and a row of answers, built the same way everywhere.
///
/// <typeparamref name="T"/> is what each answer is worth to the caller — a bool, an enum, the line
/// of text that was typed. Closing the window is an answer too, and the dialog names which one with
/// <see cref="Dismissed"/>; one that never names it gets <c>default(T)</c>.
///
/// The body is the caller's; everything around it — size, colours, where the buttons sit and in
/// which order — belongs here, so no dialog has to decide it again.
/// </summary>
/// <example>
/// <code>
/// bool register = await new CmmDialog&lt;bool&gt;("Register nxm:// protocol", body)
///     .Choice("Not now", false)
///     .Primary("Register", true)
///     .ShowAsync(parent);
/// </code>
/// </example>
public sealed class CmmDialog<T>
{
    private readonly string  _title;
    private readonly Control _body;
    private readonly List<(string Label, CmmButtonKind Kind, Func<T> Value)> _choices = new();

    private T       _dismissed = default!;
    private double  _width     = 420;
    private double? _height;

    private Action<Window, Action<T>>? _opened;

    public CmmDialog(string title, Control body)
    {
        _title = title;
        _body  = body;
    }

    /// <summary>An ordinary answer. They appear left to right in the order they are added.</summary>
    public CmmDialog<T> Choice(string label, T value) => Choice(label, () => value);

    /// <inheritdoc cref="Choice(string, T)"/>
    /// <param name="value">Read when the button is pressed, for an answer the body holds.</param>
    public CmmDialog<T> Choice(string label, Func<T> value)
    {
        _choices.Add((label, CmmButtonKind.Outline, value));
        return this;
    }

    /// <summary>The answer the dialog exists to get. Belongs last, where the eye lands.</summary>
    public CmmDialog<T> Primary(string label, T value) => Primary(label, () => value);

    /// <inheritdoc cref="Primary(string, T)"/>
    /// <param name="value">Read when the button is pressed, for an answer the body holds.</param>
    public CmmDialog<T> Primary(string label, Func<T> value)
    {
        _choices.Add((label, CmmButtonKind.Primary, value));
        return this;
    }

    /// <summary>An answer that is destructive and hard to undo.</summary>
    public CmmDialog<T> Danger(string label, T value)
    {
        _choices.Add((label, CmmButtonKind.Danger, () => value));
        return this;
    }

    /// <summary>
    /// What closing the window is worth. Say it whenever <c>default(T)</c> is a real answer — for an
    /// enum it is the first member, and a dialog dismissed unread would come back as a decision.
    /// </summary>
    public CmmDialog<T> Dismissed(T value)
    {
        _dismissed = value;
        return this;
    }

    /// <summary>
    /// Runs once the window is up, handed the window and a way to answer and close it. For a body
    /// that can answer on its own — Enter in a text box — and for putting the focus somewhere.
    /// </summary>
    public CmmDialog<T> WhenOpened(Action<Window, Action<T>> setup)
    {
        _opened = setup;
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
    /// Shows the dialog and waits for an answer, which is <see cref="Dismissed"/> if the window was
    /// closed without one.
    /// </summary>
    public async Task<T> ShowAsync(Window owner)
    {
        var answered = new TaskCompletionSource<T>();
        var window   = Build(answered);

        window.Closed += (_, _) => answered.TrySetResult(_dismissed);
        await window.ShowDialog(owner);

        return await answered.Task;
    }

    private Window Build(TaskCompletionSource<T> answered)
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

        void Answer(T value)
        {
            answered.TrySetResult(value);
            window.Close();
        }

        foreach (var (label, kind, value) in _choices)
            buttons.Children.Add(CmmControls.Button(label, () => Answer(value()), kind));

        if (_opened is { } setup) window.Opened += (_, _) => setup(window, Answer);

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
