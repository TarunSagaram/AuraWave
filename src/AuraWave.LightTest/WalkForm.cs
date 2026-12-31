using System.Diagnostics;
using System.Text.Json;
using AuraWave.Core;

namespace AuraWave.LightTest;

/// <summary>Fades one lamp at a time to white with the rest off, and records what the person saw.</summary>
internal sealed class WalkForm : TestForm
{
    private static readonly TimeSpan LookTime = TimeSpan.FromSeconds(3);

    private sealed record Answer(int Lamp, float XMm, float YMm, float ZMm, string Purposes, bool Lit, string Where);

    private readonly Answer?[] _answers;
    private readonly string _path = Program.ResultPath("walk");
    private readonly TextBox _where = new() { Width = 380, Font = new Font("Segoe UI", 11), PlaceholderText = "for example: front edge, far left" };
    private readonly Button _lit, _notLit, _back;
    private readonly Stopwatch _shown = new();
    private readonly int _first = Program.EdgeOnly ? 4 : 0; // 0 to 3 are the keyboard zones
    private int _lamp;

    public WalkForm(ILampDevice device) : base(device, "AuraWave light test: walk")
    {
        _answers = new Answer?[device.Lamps.Count];
        _lit = MakeButton("It lit (Enter)", (_, _) => Record(true));
        _notLit = MakeButton("Nothing lit (F2)", (_, _) => Record(false));
        _back = MakeButton("Go back (F3)", (_, _) => Show(_lamp - 1));
        AcceptButton = _lit;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2) _notLit.PerformClick();
            if (e.KeyCode == Keys.F3) _back.PerformClick();
        };
        var label = new Label { Text = "Where was it?", AutoSize = true, Font = new Font("Segoe UI", 11), Margin = new Padding(0, 4, 8, 0) };
        Controls.Add(Info);
        Controls.Add(Heading);
        Controls.Add(MakeRow(label, _where));
        Controls.Add(MakeRow(_lit, _notLit, _back));
        Show(_first);
    }

    private void Show(int lamp)
    {
        _lamp = lamp;
        Lights.SetAll(RgbColor.Black);
        Lights.SetTarget(lamp, RgbColor.White);
        _shown.Reset();
        var l = Device.Lamps[lamp];
        Heading.Text = $"Light {lamp}  ({lamp - _first + 1} of {Device.Lamps.Count - _first})";
        _where.Text = _answers[lamp]?.Where ?? "";
        _where.Focus();
        OnLightTick();
        _hint = $"Windows says: {l.Position.X * 1000:F0} mm from the left, {l.Position.Y * 1000:F0} mm from the back, purpose {l.Purposes}.";
    }

    private string _hint = "";

    protected override void OnLightTick()
    {
        // Time only counts while the lights are really ours.
        if (Lights.InControl) _shown.Start(); else _shown.Reset();
        bool ready = _shown.Elapsed >= LookTime;
        Info.Text = (!Lights.InControl ? "Waiting for Windows to hand over the lights. Click this window to bring it to the front."
            : ready ? "Everything else is off. Is any light on? Say where: left, right, front or back."
            : "Fading in...") + "\n\n" + _hint;
        _lit.Enabled = _notLit.Enabled = ready;
        _back.Enabled = _lamp > _first;
    }

    private void Record(bool lit)
    {
        var l = Device.Lamps[_lamp];
        _answers[_lamp] = new Answer(_lamp, l.Position.X * 1000, l.Position.Y * 1000, l.Position.Z * 1000, l.Purposes, lit, _where.Text.Trim());
        // Saved after every answer, so closing early keeps what was recorded.
        File.WriteAllText(_path, JsonSerializer.Serialize(new
        {
            Device = Device.Name,
            MinUpdateIntervalMs = Device.MinUpdateInterval.TotalMilliseconds,
            Complete = _answers.Skip(_first).All(a => a is not null),
            Lamps = _answers.Where(a => a is not null),
        }, new JsonSerializerOptions { WriteIndented = true }));

        if (_lamp + 1 < Device.Lamps.Count) { Show(_lamp + 1); return; }
        StopLights();
        MessageBox.Show(this, $"All done. Results saved to:\n{_path}", Text);
        Close();
    }
}
