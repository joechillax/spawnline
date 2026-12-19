using RBX_Alt_Manager.Forms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    public partial class AccountUtils : Form
    {
        // sorry i got lazy with this part of code and didnt name any elemennts

        public AccountUtils()
        {
            AccountManager.SetDarkBar(Handle);

            InitializeComponent();
            this.Rescale(); Load += (s, e) => // the restyle folds loose labels into placeholders, so section heads, hint and note go in after it
            {
                Relayout(); ShellSkin.Restyle(this);
                Label Text(string t, Rectangle r, Font f, Color c) { var l = new Label { Text = t, AutoSize = false, Bounds = r, ForeColor = c, BackColor = Color.Transparent, Font = f }; Controls.Add(l); l.BringToFront(); return l; }
                foreach (var (t, at) in Heads) Text(t, new Rectangle(at, new Size(AccountManager.S(240), AccountManager.S(20))), AccountManager.FontCaps, AccountManager.Pal.Sub);
                Text("Needed for password and email changes.", HintRect, AccountManager.FontBody, AccountManager.Pal.Grey).TextAlign = ContentAlignment.MiddleLeft;
                Text("Changes apply to the account selected in the main window.", NoteRect, AccountManager.FontBody, AccountManager.Pal.Sub).TextAlign = ContentAlignment.MiddleLeft;
            };
        }

        // the designer layout overlaps once boxes get their rounded frames: a two-column grid, one action per row

        private readonly List<(string, Point)> Heads = new List<(string, Point)>();
        private Rectangle HintRect, NoteRect;

        private void Relayout()
        {
            int S(int v) => AccountManager.S(v);
            int w = S(240), half = S(116), x1 = S(16), x2 = S(272), h = S(32), gap = S(12), head = S(28);
            // rows grouped under section heads: Security 0-2, Profile 3, Friends 4, Privacy 5, then a footer
            int[] starts = { 0, 3, 4, 5 }; string[] names = { "SECURITY", "PROFILE", "FRIENDS", "PRIVACY" };
            int Y(int row) => S(14) + row * (h + gap) + head * starts.Count(st => st <= row);
            for (int i = 0; i < starts.Length; i++) Heads.Add((names[i], new Point(x1, Y(starts[i]) - S(24))));
            void Field(TextBox t, string cue, int row) { t.Text = ""; t.Width = w; t.Location = new Point(x1, Y(row) + (h - t.Height) / 2); t.Anchor = AnchorStyles.Top | AnchorStyles.Left; AccountManager.Placeholder(t, cue); }
            void Act(Control c, int row, int col = 0, bool wide = true) { c.Bounds = new Rectangle(x2 + col * (half + S(8)), Y(row), wide ? w : half, h); c.Anchor = AnchorStyles.Top | AnchorStyles.Left; }
            label1.Visible = label2.Visible = label3.Visible = label4.Visible = false;
            button2.Tag = "danger"; // signs every other session out: in the footer, away from the password fields
            Field(textBox1, "Current password", 0); HintRect = new Rectangle(x2, Y(0), w, h);
            Field(textBox2, "New password", 1); Act(button1, 1);
            Field(textBox3, "New email", 2); Act(button3, 2);
            Field(DisplayName, "Display name", 3); Act(SetDisplayName, 3);
            Field(Username, "Target username", 4); Act(AddFriend, 4, 0, false); Act(Block, 4, 1, false);
            Field(textBox5, "PIN", 5); Act(button7, 5, 0, false);
            WhoFollow.Bounds = new Rectangle(x2 + half + S(8), Y(5) + (h - WhoFollow.Height) / 2, half, WhoFollow.Height); WhoFollow.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            int foot = Y(6) + S(12); // a gap, then the note left and the danger action right
            NoteRect = new Rectangle(x1, foot, w, h); Act(button2, 6); button2.Top = foot;
            ClientSize = new Size(x2 + w + S(16), foot + h + S(16));
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        }

        public void ApplyTheme()
        {
            BackColor = ThemeEditor.FormsBackground;
            ForeColor = ThemeEditor.FormsForeground;

            foreach (Control control in this.Controls)
            {
                if (control is Button || control is CheckBox)
                {
                    if (control is Button)
                    {
                        Button b = control as Button;
                        b.FlatStyle = ThemeEditor.ButtonStyle;
                        b.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;
                    }

                    if (!(control is CheckBox)) control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is TextBox || control is RichTextBox)
                {
                    if (control is Classes.BorderedTextBox)
                    {
                        Classes.BorderedTextBox b = control as Classes.BorderedTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    if (control is Classes.BorderedRichTextBox)
                    {
                        Classes.BorderedRichTextBox b = control as Classes.BorderedRichTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    control.BackColor = ThemeEditor.TextBoxesBackground;
                    control.ForeColor = ThemeEditor.TextBoxesForeground;
                }
                else if (control is Label)
                {
                    control.BackColor = ThemeEditor.LabelTransparent ? Color.Transparent : ThemeEditor.LabelBackground;
                    control.ForeColor = ThemeEditor.LabelForeground;
                }
                else if (control is ListBox)
                {
                    control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
            }
        }

        private void AccountUtils_FormClosing(object sender, FormClosingEventArgs e)
        {
            e.Cancel = true;
            this.Hide();
        }

        private void WhoFollow_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            AccountManager.SelectedAccount.SetFollowPrivacy(WhoFollow.SelectedIndex);
        }

        private void button2_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            DialogResult result = MessageBox.Show($"Are you sure you want to sign out of all other sessions?", "Spawnline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes)
                AccountManager.SelectedAccount.LogOutOfOtherSessions();
        }

        private void button7_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            AccountManager.SelectedAccount.UnlockPin(textBox5.Text);
        }

        private void textBox5_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            if (e.KeyChar == (char)Keys.Enter)
            {
                AccountManager.SelectedAccount.UnlockPin(textBox5.Text);
                button7.Focus();

                return;
            }

            e.Handled = !char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar);
        }

        private void textBox5_Enter(object sender, EventArgs e)
        {
            textBox5.Text = "";
        }

        private void button1_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            AccountManager.SelectedAccount.ChangePassword(textBox1.Text, textBox2.Text);
        }

        private void button3_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            AccountManager.SelectedAccount.ChangeEmail(textBox1.Text, textBox3.Text);
        }

        private void Block_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            bool WasUnblocked = false;

            try
            {
                if (AccountManager.SelectedAccount.TogglePlayerBlocked(Username.Text, ref WasUnblocked))
                    MessageBox.Show($"{(WasUnblocked ? "Unb" : "B")}locked {Username.Text}");
                else
                    MessageBox.Show($"Failed to {(WasUnblocked ? "Unb" : "B")}lock {Username.Text}");
            }
            catch (Exception x) { MessageBox.Show($"Failed to {(WasUnblocked ? "Unb" : "B")}lock {Username.Text}\n\n{x.Message}"); }
        }

        private void SetDisplayName_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            try
            {
                AccountManager.SelectedAccount.SetDisplayName(DisplayName.Text);
                MessageBox.Show($"Successfully set {AccountManager.SelectedAccount.Username}'s Display Name to {DisplayName.Text}", "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception x) { MessageBox.Show(x.Message, "Spawnline", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void AddFriend_Click(object sender, EventArgs e)
        {
            if (AccountManager.SelectedAccount == null) return;

            AccountManager.SelectedAccount.SendFriendRequest(Username.Text);
        }
    }
}