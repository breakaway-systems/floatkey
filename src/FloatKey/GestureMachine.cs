using System;
using System.Windows;

namespace FloatKey;

/// <summary>What the gesture machine asks the button window to do. The window owns timers, windows and input.</summary>
internal interface IGestureHost
{
    /// <summary>Screen pixels per DIP for the button.</summary>
    double Scale { get; }
    void StartHoldTimer();
    void StopHoldTimer();
    void SetPressed(bool pressed);

    /// <summary>The armed swipe direction changed (None = not armed). Drives the nudge, the hint and hold-to-repeat.</summary>
    void SetSwipe(SwipeDir dir);

    /// <summary>
    /// The gesture ended while <paramref name="dir"/> was armed. <paramref name="released"/> is true for a normal
    /// release (fire once unless it already repeated) and false for a cancel (fire nothing).
    /// </summary>
    void EndSwipe(SwipeDir dir, bool released);

    void FireTap();

    /// <summary>Shows or hides the half circle together with its backdrop and the X on the button.</summary>
    void SetMenuOpen(bool open);

    void DragTo(Point screen);

    /// <summary>Snap to the nearest edge and save the position.</summary>
    void EndDrag();
}

/// <summary>
/// The button's gesture state machine, free of windows and timers so it can be tested on its own.
///
/// Pending: pressed, no real movement yet (tap if released; the menu opens if held).
/// Moved: past the tap slop but short of a swipe (release does nothing).
/// Swiping: past the swipe threshold in one direction (release fires it; held, a keys swipe repeats).
/// Revealed: the hold delay elapsed and the menu opened with the finger still down. Releasing leaves the
///   menu open; moving past the tap slop closes it and starts moving the button instead.
/// Dragging: the button follows the finger.
/// Closing: pressed while the menu is open (the button shows an X); release closes the menu.
/// Inert: the rest of a press whose menu was closed by something else; ignored until release.
/// </summary>
internal sealed class GestureMachine
{
    public enum State { Idle, Pending, Moved, Swiping, Revealed, Dragging, Closing, Inert }

    public const double TapSlopDip = 10;
    public const double SwipeThresholdDip = 24;

    private readonly IGestureHost _host;
    private Point _start;

    public GestureMachine(IGestureHost host) => _host = host;

    public State Current { get; private set; } = State.Idle;

    /// <summary>The armed swipe direction, or None.</summary>
    public SwipeDir Swipe { get; private set; } = SwipeDir.None;

    /// <summary>The half circle is open (it stays open after release until closed).</summary>
    public bool MenuOpen { get; private set; }

    /// <summary>Starts a press. Returns false (and does nothing) if one is already in progress.</summary>
    public bool Down(Point screen)
    {
        if (Current != State.Idle) return false;
        _start = screen;
        Swipe = SwipeDir.None;
        if (MenuOpen)
        {
            // The button is an X while the menu is open: no tap, swipes or hold.
            Current = State.Closing;
        }
        else
        {
            Current = State.Pending;
            _host.StartHoldTimer();
        }
        _host.SetPressed(true);
        return true;
    }

    public void Move(Point screen)
    {
        var d = screen - _start;
        double scale = _host.Scale;
        switch (Current)
        {
            case State.Pending:
            case State.Moved:
            case State.Swiping:
                if (Current == State.Pending && d.Length > TapSlopDip * scale)
                {
                    // Moved too far for a tap or a hold.
                    _host.StopHoldTimer();
                    Current = State.Moved;
                }
                if (Current != State.Pending)
                {
                    var dir = d.Length >= SwipeThresholdDip * scale ? Classify(d) : SwipeDir.None;
                    Current = dir == SwipeDir.None ? State.Moved : State.Swiping;
                    if (dir != Swipe)
                    {
                        Swipe = dir;
                        _host.SetSwipe(dir);
                    }
                }
                break;
            case State.Revealed:
                if (d.Length > TapSlopDip * scale)
                {
                    // Hold, then drag: the menu gives way and the button follows the finger.
                    SetMenu(false);
                    Current = State.Dragging;
                    _host.DragTo(screen);
                }
                break;
            case State.Dragging:
                _host.DragTo(screen);
                break;
        }
    }

    /// <summary>The hold delay elapsed.</summary>
    public void HoldElapsed()
    {
        _host.StopHoldTimer();
        if (Current != State.Pending) return;
        Current = State.Revealed;
        SetMenu(true);
    }

    public void Up(Point screen) => End(cancelled: false);

    /// <summary>Capture lost or input cancelled: end the press without firing.</summary>
    public void Cancel() => End(cancelled: true);

    /// <summary>Closes the half circle from outside the press: backdrop tap, slot, gear, arrow button, reload, display change.</summary>
    public void CloseMenu()
    {
        SetMenu(false);
        if (Current is State.Revealed or State.Closing) Current = State.Inert;
    }

    private void End(bool cancelled)
    {
        _host.StopHoldTimer();
        var state = Current;
        var swipe = Swipe;
        Current = State.Idle;
        Swipe = SwipeDir.None;
        if (swipe != SwipeDir.None) _host.EndSwipe(swipe, released: !cancelled && state == State.Swiping);
        _host.SetPressed(false);

        switch (state)
        {
            case State.Pending:
                if (!cancelled) _host.FireTap();
                break;
            case State.Dragging:
                _host.EndDrag();
                break;
            case State.Closing:
                if (!cancelled) SetMenu(false);
                break;
            // Revealed: the menu stays open. Moved, Swiping (handled above), Inert: nothing more.
        }
    }

    private void SetMenu(bool open)
    {
        if (MenuOpen == open) return;
        MenuOpen = open;
        _host.SetMenuOpen(open);
    }

    /// <summary>Dominant axis wins.</summary>
    public static SwipeDir Classify(Vector d) =>
        Math.Abs(d.Y) >= Math.Abs(d.X)
            ? (d.Y < 0 ? SwipeDir.Up : SwipeDir.Down)
            : (d.X < 0 ? SwipeDir.Left : SwipeDir.Right);
}
