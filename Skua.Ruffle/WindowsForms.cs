// Nearly every community script includes CoreBots.cs, which uses System.Windows.Forms for one joke
// progress window. These types only let it compile; showing the window does nothing.

using System.Drawing;

namespace System.Windows.Forms;

public delegate void MethodInvoker();

public enum DockStyle { None, Top, Bottom, Left, Right, Fill }

public enum FormBorderStyle { None, FixedSingle, Fixed3D, FixedDialog, Sizable }

public enum FormStartPosition { Manual, CenterScreen, WindowsDefaultLocation }

public enum ProgressBarStyle { Blocks, Continuous, Marquee }

#pragma warning disable CS0067 // The events are never raised

public class Control : IDisposable
{
    public List<Control> Controls { get; } = new();
    public string Text { get; set; } = string.Empty;
    public Size Size { get; set; }
    public DockStyle Dock { get; set; }
    public Color ForeColor { get; set; }
    public Color BackColor { get; set; }

    public event EventHandler? Paint;

    public object? Invoke(Delegate method) => method.DynamicInvoke();

    public void Dispose() => GC.SuppressFinalize(this);
}

public class Form : Control
{
    public FormStartPosition StartPosition { get; set; }
    public FormBorderStyle FormBorderStyle { get; set; }
    public bool MaximizeBox { get; set; }
    public bool MinimizeBox { get; set; }

    public event EventHandler? Shown;

    public void Close()
    { }
}

public class ProgressBar : Control
{
    public int Minimum { get; set; }
    public int Maximum { get; set; }
    public int Value { get; set; }
    public ProgressBarStyle Style { get; set; }
}

public static class Application
{
    public static void Run(Form form)
    { }
}
