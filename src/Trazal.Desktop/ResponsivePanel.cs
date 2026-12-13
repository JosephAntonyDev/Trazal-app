using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Trazal.Desktop.Modules.Presupuesto.Presentation;

namespace Trazal.Desktop
{
    // Data grids need a bounded viewport; flowing pages measure naturally so PageViewport is the single scroll container.
    public sealed class PageMinimumHeightConverter : System.Windows.Data.IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var page = values.Length > 0 ? values[0] : null;
            var narrow = values.Length < 2 || !(values[1] is double width) || width < 850;
            var viewport = values.Length > 2 && values[2] is double vh && vh > 0 ? vh : 0d;

            double minHeight;
            if (page is WorkViewModel) minHeight = narrow ? 780d : 620d;
            else if (page is BudgetViewModel) minHeight = narrow ? 740d : 580d;
            else if (page is ImportViewModel) minHeight = narrow ? 900d : 760d;
            else if (page is SyncViewModel) minHeight = narrow ? 600d : 480d;
            else return double.NaN;

            return Math.Max(minHeight, viewport);
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    // Equal-width cards/fields, skipping collapsed elements and leaving no empty gutter at intermediate window sizes.
    public sealed class ResponsivePanel : Panel
    {
        public int ColumnsLimit { get; set; } = 2;
        public double MinimumItemWidth { get; set; } = 310;
        public double Gap { get; set; } = 22;
        private int Columns(double width) => Math.Max(1, Math.Min(ColumnsLimit, (int)((width + Gap) / (MinimumItemWidth + Gap))));

        private List<UIElement> VisibleChildren()
        {
            var list = new List<UIElement>(InternalChildren.Count);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                if (child != null && child.Visibility != Visibility.Collapsed)
                    list.Add(child);
            }
            return list;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? MinimumItemWidth : availableSize.Width;
            var visible = VisibleChildren();
            if (visible.Count == 0) return new Size(width, 0);

            var columns = Columns(width);
            var itemWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
            double totalHeight = 0, rowHeight = 0;
            for (int i = 0; i < visible.Count; i++)
            {
                var child = visible[i];
                child.Measure(new Size(itemWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                if (i % columns == columns - 1 || i == visible.Count - 1)
                {
                    totalHeight += rowHeight + Gap;
                    rowHeight = 0;
                }
            }
            return new Size(width, Math.Max(0, totalHeight - Gap));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var visible = VisibleChildren();
            if (visible.Count == 0) return finalSize;

            int columns = Columns(finalSize.Width);
            var width = Math.Max(0, (finalSize.Width - Gap * (columns - 1)) / columns);
            double top = 0;
            for (int start = 0; start < visible.Count; start += columns)
            {
                double height = 0;
                int end = Math.Min(start + columns, visible.Count);
                for (int j = start; j < end; j++) height = Math.Max(height, visible[j].DesiredSize.Height);
                for (int j = start; j < end; j++) visible[j].Arrange(new Rect((j - start) * (width + Gap), top, width, height));
                top += height + Gap;
            }
            return finalSize;
        }
    }

    // Two-column desktop split (e.g. Chart + Diagnostics or Master + Detail) that stacks cleanly below Breakpoint.
    public sealed class SplitPanel : Panel
    {
        public double PrimaryRatio { get; set; } = 0.62;
        public double Breakpoint { get; set; } = 880;
        public double Gap { get; set; } = 18;
        public bool StretchHeight { get; set; }

        private List<UIElement> VisibleChildren()
        {
            var list = new List<UIElement>(InternalChildren.Count);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                if (child != null && child.Visibility != Visibility.Collapsed)
                    list.Add(child);
            }
            return list;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var children = VisibleChildren();
            if (children.Count == 0) return new Size(0, 0);

            double width = double.IsInfinity(availableSize.Width) ? Breakpoint : availableSize.Width;
            if (children.Count < 2 || width < Breakpoint)
            {
                double stackedHeight = 0;
                for (int i = 0; i < children.Count; i++)
                {
                    children[i].Measure(new Size(width, double.PositiveInfinity));
                    stackedHeight += children[i].DesiredSize.Height + (i > 0 ? Gap : 0);
                }
                return new Size(double.IsInfinity(availableSize.Width) ? 0 : width, stackedHeight);
            }

            double leftWidth = Math.Max(0, Math.Floor((width - Gap) * PrimaryRatio));
            double rightWidth = Math.Max(0, width - Gap - leftWidth);
            children[0].Measure(new Size(leftWidth, double.PositiveInfinity));
            children[1].Measure(new Size(rightWidth, double.PositiveInfinity));
            double height = Math.Max(children[0].DesiredSize.Height, children[1].DesiredSize.Height);
            for (int i = 2; i < children.Count; i++)
            {
                children[i].Measure(new Size(width, double.PositiveInfinity));
                height += Gap + children[i].DesiredSize.Height;
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var children = VisibleChildren();
            if (children.Count == 0) return new Size(finalSize.Width, 0);

            if (children.Count < 2 || finalSize.Width < Breakpoint)
            {
                double y = 0;
                for (int i = 0; i < children.Count; i++)
                {
                    double h = children[i].DesiredSize.Height;
                    children[i].Arrange(new Rect(0, y, finalSize.Width, h));
                    y += h + Gap;
                }
                return new Size(finalSize.Width, Math.Max(0, y - Gap));
            }

            double leftWidth = Math.Max(0, Math.Floor((finalSize.Width - Gap) * PrimaryRatio));
            double rightWidth = Math.Max(0, finalSize.Width - Gap - leftWidth);
            double topHeight = Math.Max(children[0].DesiredSize.Height, children[1].DesiredSize.Height);
            children[0].Arrange(new Rect(0, 0, leftWidth, StretchHeight ? topHeight : children[0].DesiredSize.Height));
            children[1].Arrange(new Rect(leftWidth + Gap, 0, rightWidth, StretchHeight ? topHeight : children[1].DesiredSize.Height));

            double nextY = topHeight;
            for (int i = 2; i < children.Count; i++)
            {
                nextY += Gap;
                double h = children[i].DesiredSize.Height;
                children[i].Arrange(new Rect(0, nextY, finalSize.Width, h));
                nextY += h;
            }
            return new Size(finalSize.Width, nextY);
        }
    }
}
