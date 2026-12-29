using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace AtlasForge;

internal sealed partial class DockController
{
    // Let Avalonia arrange inert stand-ins. The live tabs keep their original bounds
    // for hit testing, and the selected plugin control stays in the visual tree.
    sealed class TabReorderPreview
    {
        readonly DockTab dragged;
        readonly Panel headers;
        readonly WrapPanel layout = CreateHeaderLayout();
        readonly List<(DockTab Tab, Border Box, TranslateTransform Offset)> siblings = [];
        readonly Border placeholder;
        readonly Border? gap;
        readonly int originalIndex;
        readonly TranslateTransform follow = new();
        int lastIndex = -1;
        double lastWidth;
        public DockStrip Strip { get; }

        public TabReorderPreview(DockStrip strip, DockTab dragged, Canvas? overlay = null)
        {
            Strip = strip;
            headers = strip.ItemsPanelRoot!;
            this.dragged = dragged;
            originalIndex = overlay == null ? strip.Items.IndexOf(dragged) : strip.ItemCount;
            var size = dragged.DesiredSize;
            if (size.Width == 0)
            {
                var header = (Control)dragged.Header!;
                header.Measure(Size.Infinity);
                size = new(
                    header.DesiredSize.Width + dragged.Padding.Left + dragged.Padding.Right,
                    dragged.MinHeight
                );
            }
            placeholder = new Border { Width = size.Width, Height = size.Height };
            if (overlay == null)
            {
                dragged.ZIndex = 10;
                dragged.Background = AtlasForge.Theme.Raised;
                dragged.RenderTransform = follow;
            }
            else
            {
                gap = new Border
                {
                    Background = AtlasForge.Theme.Mint,
                    Opacity = .25,
                    CornerRadius = new(4),
                };
                overlay.Children.Add(gap);
            }
            foreach (var tab in strip.Tabs)
            {
                if (tab == dragged)
                    continue;
                var box = new Border { Width = tab.DesiredSize.Width, Height = tab.DesiredSize.Height };
                var offset = new TranslateTransform
                {
                    Transitions = new Transitions
                    {
                        Slide(TranslateTransform.XProperty),
                        Slide(TranslateTransform.YProperty),
                    },
                };
                siblings.Add((tab, box, offset));
                layout.Children.Add(box);
                tab.RenderTransform = offset;
            }
        }

        static DoubleTransition Slide(AvaloniaProperty property) =>
            new()
            {
                Property = property,
                Duration = TimeSpan.FromMilliseconds(110),
                Easing = new CubicEaseOut(),
            };

        public void Move(Vector delta, TabInsertion? slot)
        {
            var width = headers.Bounds.Width;
            if (gap == null)
            {
                var bounds = dragged.Bounds;
                follow.X = Math.Clamp(delta.X, -bounds.Left, Math.Max(-bounds.Left, width - bounds.Right));
            }
            var index = originalIndex;
            if (slot != null)
            {
                var anchor = siblings.FindIndex(item => item.Tab.Id == slot.Anchor);
                if (anchor >= 0)
                    index = anchor + (slot.Before ? 0 : 1);
            }
            if (index == lastIndex && width == lastWidth)
                return;
            if (index != lastIndex)
            {
                layout.Children.Remove(placeholder);
                layout.Children.Insert(index, placeholder);
            }
            lastIndex = index;
            lastWidth = width;
            layout.Measure(new Size(width, double.PositiveInfinity));
            layout.Arrange(new Rect(0, 0, width, layout.DesiredSize.Height));
            foreach (var (tab, box, offset) in siblings)
            {
                offset.X = box.Bounds.X - tab.Bounds.X;
                offset.Y = box.Bounds.Y - tab.Bounds.Y;
            }
            var position = placeholder.Bounds;
            if (
                gap?.Parent is Canvas canvas
                && headers.TranslatePoint(position.Position, canvas) is { } origin
            )
            {
                gap.Width = position.Width;
                gap.Height = position.Height;
                Canvas.SetLeft(gap, origin.X);
                Canvas.SetTop(gap, origin.Y);
            }
            else
                follow.Y = position.Y - dragged.Bounds.Y;
        }

        public void Clear()
        {
            foreach (var (tab, _, _) in siblings)
                tab.ClearValue(Visual.RenderTransformProperty);
            if (gap?.Parent is Canvas canvas)
                canvas.Children.Remove(gap);
            else
            {
                dragged.ClearValue(Visual.RenderTransformProperty);
                dragged.ClearValue(Visual.ZIndexProperty);
                dragged.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
            }
        }
    }
}
