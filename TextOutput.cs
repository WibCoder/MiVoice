using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class UnicodeTextOutput : ITextOutput
{
    [StructLayout(LayoutKind.Sequential)] internal struct Keyboard { public ushort Vk, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct Mouse { public int X,Y; public uint Data,Flags,Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] internal struct Payload { [FieldOffset(0)] public Keyboard Key; [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)] internal struct Input { public uint Type; public Payload Value; }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint count, Input[] input, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static string SingleLine(string text) { return InputJournal.NormalizeOutput(text); }
    public void Write(string text, IntPtr expectedForeground)
    {
        text = SingleLine(text);
        if (string.IsNullOrWhiteSpace(text)) { Program.Log("TEXT OUTPUT skipped empty transcript"); return; }
        if (text.Length > 4096) throw new InvalidOperationException("Transcript too long for one input batch; text retained on disk");
        if (expectedForeground == IntPtr.Zero || GetForegroundWindow() != expectedForeground) throw new InvalidOperationException("Foreground changed since microphone start; transcript retained, no automatic insertion");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (ModifiersDown())
        {
            if (timer.Elapsed.TotalSeconds > 2) throw new InvalidOperationException("Modifier key still held; no automatic insertion");
            Thread.Sleep(20);
        }
        if (GetForegroundWindow() != expectedForeground) throw new InvalidOperationException("Foreground changed while waiting for modifier release");
        var events = new Input[text.Length * 2];
        for (int i=0; i<text.Length; i++)
        {
            if (char.IsControl(text[i])) throw new InvalidOperationException("Control character rejected; no Enter/Escape or command keys are generated");
            events[i*2] = new Input { Type=1, Value=new Payload { Key=new Keyboard { Vk=0, Scan=text[i], Flags=4 } } };
            events[i*2+1] = new Input { Type=1, Value=new Payload { Key=new Keyboard { Vk=0, Scan=text[i], Flags=6 } } };
        }
        int size = Marshal.SizeOf(typeof(Input));
        uint sent = SendInput((uint)events.Length, events, size);
        int error = Marshal.GetLastWin32Error();
        Program.Log("SendInput unicode events=" + sent + "/" + events.Length + " INPUT size=" + size + " Win32Error=" + error + "; Enter events=0; clipboard unchanged");
        if (sent != events.Length) throw new Win32Exception(error, "SendInput incomplete; Windows UIPI may block higher-integrity targets; no bypass attempted");
    }
    static bool ModifiersDown() { foreach (int key in new [] {0x10,0x11,0x12,0x5b,0x5c}) if ((GetAsyncKeyState(key) & 0x8000) != 0) return true; return false; }
}

internal static class InputVerification
{
    // Only a disposable native test text box, not the product UI; never targets user documents.
    internal static int Run()
    {
        int result = 1;
        Exception failure = null;
        var thread = new Thread(() =>
        {
            using (var form = new System.Windows.Forms.Form())
            using (var box = new System.Windows.Forms.TextBox())
            using (var timer = new System.Windows.Forms.Timer())
            {
                form.Text = "MiVoice Unicode input verification (closes automatically)";
                form.Width=680; form.Height=180;
                box.Multiline=true; box.Dock=System.Windows.Forms.DockStyle.Fill; form.Controls.Add(box);
                string text = "中文输入测试 ABC 123 🧪\r\n不自动提交";
                int stage=0, enterKeys=0;
                box.KeyDown += (s,e) => { if (e.KeyCode == System.Windows.Forms.Keys.Enter) enterKeys++; };
                timer.Interval=700;
                timer.Tick += (s,e) =>
                {
                    try
                    {
                        if (stage++ == 0)
                        {
                            box.Focus(); form.Activate();
                            new UnicodeTextOutput().Write(text, form.Handle);
                        }
                        else
                        {
                            bool ok = box.Text == UnicodeTextOutput.SingleLine(text) && enterKeys == 0;
                            Program.Log("INPUT VERIFICATION actual=" + box.Text + " Enter key events=" + enterKeys + " result=" + (ok ? "PASS" : "FAIL"));
                            result=ok?0:1; timer.Stop(); form.Close();
                        }
                    }
                    catch (Exception ex) { failure=ex; timer.Stop(); form.Close(); }
                };
                form.Shown += (s,e) => { box.Focus(); timer.Start(); };
                System.Windows.Forms.Application.Run(form);
            }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) throw failure;
        return result;
    }
}
