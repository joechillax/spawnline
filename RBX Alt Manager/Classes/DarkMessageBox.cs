using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Pal = RBX_Alt_Manager.AccountManager.Pal;

namespace RBX_Alt_Manager
{
    /// <summary>
    /// Dark Spawnline dialog. Its name hides System.Windows.Forms.MessageBox for all code in the RBX_Alt_Manager namespaces,
    /// so every existing MessageBox.Show call gets it without changes.
    /// </summary>
    internal static class MessageBox
    {
        public static DialogResult Show(string text) => Show(null, text, "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.None);
        public static DialogResult Show(string text, string caption) => Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) => Show(null, text, caption, buttons, MessageBoxIcon.None);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon) => Show(null, text, caption, buttons, icon);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def) => Show(null, text, caption, buttons, icon, def);
        public static DialogResult Show(IWin32Window owner, string text) => Show(owner, text, "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.None);
        public static DialogResult Show(IWin32Window owner, string text, string caption) => Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None);
        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons) => Show(owner, text, caption, buttons, MessageBoxIcon.None);

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1)
        {
            var main = AccountManager.Instance;
            if (main != null && main.IsHandleCreated && !main.IsDisposed && main.InvokeRequired) // called from a worker thread: show on the UI thread
                return (DialogResult)main.Invoke((Func<DialogResult>)(() => Show(owner, text, caption, buttons, icon, def)));

            try
            {
                using (var box = new DarkBox(text ?? "", string.IsNullOrEmpty(caption) ? "Spawnline" : caption, buttons, icon, def == MessageBoxDefaultButton.Button2 ? 1 : def == MessageBoxDefaultButton.Button3 ? 2 : 0))
                {
                    owner = owner ?? Form.ActiveForm ?? (main != null && main.Visible ? main : null);
                    if (owner == null) { box.TopMost = true; box.StartPosition = FormStartPosition.CenterScreen; }
                    return box.ShowDialog(owner);
                }
            }
            catch (Exception) { return System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon, def); } // never lose a message
        }

        sealed class DarkBox : Form
        {
            static int S(float v) => AccountManager.S(v);
            [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, int[] value, int size);
            readonly string body;

            public DarkBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, int def = 0)
            {
                body = text;
                Text = caption; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
                BackColor = Pal.Bg; ForeColor = Pal.Text; Font = AccountManager.FontBody; KeyPreview = true;
                StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.None;
                if (Program.AppIcon != null) Icon = Program.AppIcon;

                var (glyph, tint) = Glyph(icon);
                int pad = S(22), iconSize = glyph == null ? 0 : S(36), textLeft = pad + (glyph == null ? 0 : iconSize + S(16));
                int maxText = S(440);

                var size = TextRenderer.MeasureText(text, Font, new Size(maxText, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int textW = Math.Max(size.Width, S(220)), textH = Math.Max(size.Height, iconSize);

                var label = new Label { Text = text, AutoSize = false, Location = new Point(textLeft, pad + (glyph == null ? 0 : Math.Max(0, (iconSize - size.Height) / 2))), Size = new Size(textW + S(4), size.Height + S(4)), ForeColor = Pal.Text, BackColor = Pal.Bg, UseMnemonic = false };
                Controls.Add(label);

                if (glyph != null)
                {
                    var badge = new Panel { Location = new Point(pad, pad), Size = new Size(iconSize, iconSize), BackColor = Pal.Bg };
                    badge.Paint += (s, e) =>
                    {
                        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (var b = new SolidBrush(Color.FromArgb(40, tint))) e.Graphics.FillEllipse(b, 0, 0, iconSize - 1, iconSize - 1);
                        using (var f = new Font("Segoe MDL2 Assets", 13f))
                        using (var b = new SolidBrush(tint))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            e.Graphics.DrawString(glyph, f, b, new RectangleF(0, 1, iconSize, iconSize), sf);
                    };
                    Controls.Add(badge);
                }

                // button bar
                var results = Results(buttons);
                int bh = S(34), bw = S(96), gap = S(8), barH = bh + S(28);
                int contentW = textLeft + textW + pad;
                int buttonsW = results.Length * bw + (results.Length - 1) * gap + pad * 2;
                int width = Math.Max(contentW, Math.Max(buttonsW, S(340)));
                int contentH = pad + textH + pad;

                var bar = new Panel { Dock = DockStyle.Bottom, Height = barH, BackColor = Pal.Side };
                bar.Paint += (s, e) => { using (var p = new Pen(Pal.Line)) e.Graphics.DrawLine(p, 0, 0, bar.Width, 0); };
                int x = width - pad - bw;
                for (int i = results.Length - 1; i >= 0; i--)
                {
                    var r = results[i];
                    var b = new ShellButton { Text = Label(r), Size = new Size(bw, bh), Location = new Point(x, (barH - bh) / 2), Kind = i == Math.Min(def, results.Length - 1) ? ShellButton.Style.Primary : ShellButton.Style.Secondary }; // the default answer is the filled one
                    b.Click += (s, e) => { DialogResult = r; Close(); };
                    bar.Controls.Add(b);
                    x -= bw + gap;
                }
                Controls.Add(bar);

                ClientSize = new Size(width, contentH + barH);
                var cancel = results.Contains(DialogResult.Cancel) ? DialogResult.Cancel : results.Contains(DialogResult.No) ? DialogResult.No : results.Length == 1 ? results[0] : DialogResult.None;
                KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { DialogResult = results[Math.Min(def, results.Length - 1)]; Close(); }
                    else if (e.KeyCode == Keys.Escape && cancel != DialogResult.None) { DialogResult = cancel; Close(); }
                    else if (e.Control && e.KeyCode == Keys.C) try { Clipboard.SetText($"{Text}\r\n\r\n{body}"); } catch { }
                };
                FormClosing += (s, e) => { if (DialogResult == DialogResult.None) { if (cancel == DialogResult.None) e.Cancel = true; else DialogResult = cancel; } };
                if (icon == MessageBoxIcon.Error || icon == MessageBoxIcon.Warning) System.Media.SystemSounds.Exclamation.Play();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                if (DwmSetWindowAttribute(Handle, 20, new[] { 1 }, 4) != 0) DwmSetWindowAttribute(Handle, 19, new[] { 1 }, 4); // dark title bar
            }

            static (string, Color) Glyph(MessageBoxIcon icon)
            {
                switch (icon)
                {
                    case MessageBoxIcon.Error: return ("", Pal.Red);         // also Hand, Stop
                    case MessageBoxIcon.Warning: return ("", Pal.Amber);     // also Exclamation
                    case MessageBoxIcon.Question: return ("", Pal.PurpleHi);
                    case MessageBoxIcon.Information: return ("", Pal.PurpleHi); // also Asterisk
                    default: return (null, Pal.Text);
                }
            }

            static DialogResult[] Results(MessageBoxButtons b)
            {
                switch (b)
                {
                    case MessageBoxButtons.OKCancel: return new[] { DialogResult.OK, DialogResult.Cancel };
                    case MessageBoxButtons.YesNo: return new[] { DialogResult.Yes, DialogResult.No };
                    case MessageBoxButtons.YesNoCancel: return new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel };
                    case MessageBoxButtons.RetryCancel: return new[] { DialogResult.Retry, DialogResult.Cancel };
                    case MessageBoxButtons.AbortRetryIgnore: return new[] { DialogResult.Retry, DialogResult.Abort, DialogResult.Ignore };
                    default: return new[] { DialogResult.OK };
                }
            }

            static string Label(DialogResult r) => r == DialogResult.OK ? "OK" : r.ToString();
        }
    }
}
