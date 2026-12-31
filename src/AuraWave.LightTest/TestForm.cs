using AuraWave.Core;

namespace AuraWave.LightTest;

/// <summary>Shared look and the timer that drives the lights. Fades take a full second.</summary>
internal abstract class TestForm : Form
{
    protected static readonly TimeSpan Fade = TimeSpan.FromSeconds(1);

    private readonly ILampDevice _device;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };

    protected LightingSession Lights { get; }
    protected Label Heading { get; } = new() { AutoSize = false, Dock = DockStyle.Top, Height = 60, Font = new Font("Segoe UI Semibold", 20) };
    protected Label Info { get; } = new() { AutoSize = false, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11) };

    protected TestForm(ILampDevice device, string title)
    {
        _device = device;
        Lights = new LightingSession(device, Fade);
        Text = title;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi; // sizes below are for 100% and scale with the display
        ClientSize = new Size(620, 400);
        Padding = new Padding(24);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Color.FromArgb(24, 24, 28);
        ForeColor = Color.White;
        _timer.Tick += (_, _) =>
        {
            Lights.Tick();
            OnLightTick();
        };
        Shown += (_, _) => { Activate(); _timer.Start(); };
    }

    protected ILampDevice Device => _device;

    protected abstract void OnLightTick();

    protected static Button MakeButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, Padding = new Padding(10, 6, 10, 6), Margin = new Padding(0, 0, 10, 0),
            Font = new Font("Segoe UI", 11), FlatStyle = FlatStyle.Flat,
        };
        button.Click += onClick;
        return button;
    }

    protected static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    protected void StopLights() => _timer.Stop();

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        Lights.Dispose();
        _device.Dispose();
        base.OnFormClosed(e);
        Application.Exit(); // ending the process is what gives the lights back to Windows
    }
}
