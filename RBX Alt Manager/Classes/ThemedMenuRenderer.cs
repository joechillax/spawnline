using RBX_Alt_Manager.Forms;
using System.Drawing;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    // Draws right-click menus in the current theme colours instead of the light Windows default.
    internal class ThemedMenuRenderer : ToolStripProfessionalRenderer
    {
        public ThemedMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? ThemeEditor.FormsForeground : ThemeEditor.LabelForeground.DarkenOrBrighten(0.4f);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = ThemeEditor.FormsForeground;
            base.OnRenderArrow(e);
        }

        private class Colors : ProfessionalColorTable
        {
            private static Color Back => ThemeEditor.FormsBackground.DarkenOrBrighten(0.08f);
            private static Color Hover => ThemeEditor.Accent;

            public override Color ToolStripDropDownBackground => Back;
            public override Color ImageMarginGradientBegin => Back;
            public override Color ImageMarginGradientMiddle => Back;
            public override Color ImageMarginGradientEnd => Back;
            public override Color MenuBorder => ThemeEditor.ButtonsBorder;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color MenuItemPressedGradientBegin => Back;
            public override Color MenuItemPressedGradientEnd => Back;
            public override Color SeparatorDark => ThemeEditor.ButtonsBorder;
            public override Color SeparatorLight => Back;
            public override Color CheckBackground => Hover;
            public override Color CheckSelectedBackground => Hover;
        }
    }
}
