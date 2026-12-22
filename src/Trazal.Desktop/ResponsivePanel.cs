using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
            else if (page is WorkImportViewModel) minHeight = narrow ? 560d : 480d;
            else if (page is SyncViewModel) minHeight = narrow ? 600d : 480d;
            else return double.NaN;

            return Math.Max(minHeight, viewport);
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Calcula la altura máxima de la tarjeta modal dejando margen respecto a la ventana,
    /// pero garantizando una altura mínima utilizable en pantallas muy bajas para que los campos
    /// del formulario nunca colapsen (el ScrollViewer exterior del modal absorbe el excedente).
    /// </summary>
    public sealed class ModalCardMaxHeightConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var viewport = value is double vh && vh > 0 ? vh : 600d;
            return Math.Max(460d, viewport - 32d);
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Contenedor adaptable para PageViewport:
    /// - En páginas continuas (StackPanel), mide con altura libre para que PageViewport sea el único scroll.
    /// - En páginas con tabla principal en fila '*' (Work, Budget, Import, Sync), mide la altura real envuelta
    ///   de los encabezados, filtros y pies al ancho actual más una altura mínima cómoda para la tabla,
    ///   evitando cualquier recorte vertical cuando los controles se apilan en ventanas estrechas.
    /// </summary>
    public sealed class PageViewportHost : ContentControl
    {
        private const double DefaultStarRowMinHeight = 210d;

        public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(
            nameof(ViewportHeight),
            typeof(double),
            typeof(PageViewportHost),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public double ViewportHeight
        {
            get => (double)GetValue(ViewportHeightProperty);
            set => SetValue(ViewportHeightProperty, value);
        }

        protected override void OnContentChanged(object oldContent, object newContent)
        {
            base.OnContentChanged(oldContent, newContent);
            // Una página de alto fijo deja medido el contenido con ese límite: sin esto, la siguiente
            // hereda el alto, no crece y todo lo que queda debajo resulta inalcanzable.
            InvalidateMeasure();
        }

        private bool IsBoundedGridPage()
        {
            var page = Content;
            return page is WorkViewModel
                || page is BudgetViewModel
                || page is ImportViewModel
                || page is WorkImportViewModel
                || page is WorkPackageViewModel
                || page is SyncViewModel;
        }

        protected override Size MeasureOverride(Size constraint)
        {
            if (!IsBoundedGridPage() || double.IsInfinity(constraint.Width) || constraint.Width <= 0)
                return base.MeasureOverride(constraint);

            double width = constraint.Width;
            double viewport = ViewportHeight > 0 ? ViewportHeight : 0d;

            // Primera medición para materializar la plantilla visual si acaba de cambiar la página.
            base.MeasureOverride(new Size(width, Math.Max(1d, viewport > 0 ? viewport : 600d)));

            var pageGrid = FindPageRootGrid(this);
            if (pageGrid == null || pageGrid.RowDefinitions.Count == 0)
            {
                double fallback = Math.Max(viewport, 560d);
                base.MeasureOverride(new Size(width, fallback));
                return new Size(width, fallback);
            }

            double innerWidth = Math.Max(0d, width - pageGrid.Margin.Left - pageGrid.Margin.Right);
            double requiredHeight = MeasureRequiredGridHeight(pageGrid, innerWidth);

            double targetHeight = Math.Max(viewport, Math.Ceiling(requiredHeight));
            base.MeasureOverride(new Size(width, targetHeight));
            return new Size(width, targetHeight);
        }

        private static double MeasureRequiredGridHeight(Grid grid, double availableWidth)
        {
            int rowCount = grid.RowDefinitions.Count;
            var rowHeights = new double[rowCount];
            for (int r = 0; r < rowCount; r++)
            {
                var def = grid.RowDefinitions[r];
                rowHeights[r] = def.Height.IsAbsolute ? Math.Max(def.Height.Value, def.MinHeight) : def.MinHeight;
            }

            int childCount = VisualTreeHelper.GetChildrenCount(grid);
            for (int i = 0; i < childCount; i++)
            {
                var child = VisualTreeHelper.GetChild(grid, i) as UIElement;
                if (child == null || child.Visibility == Visibility.Collapsed)
                    continue;

                int row = rowCount > 0 ? Math.Max(0, Math.Min(rowCount - 1, Grid.GetRow(child))) : 0;
                bool isStar = rowCount == 0 || grid.RowDefinitions[row].Height.IsStar;

                double needed;
                if (!isStar)
                {
                    child.Measure(new Size(availableWidth, double.PositiveInfinity));
                    needed = child.DesiredSize.Height;
                }
                else
                {
                    needed = MeasureStarCellMinimumHeight(child, availableWidth);
                }

                if (rowCount > 0 && needed > rowHeights[row])
                    rowHeights[row] = needed;
            }

            double total = grid.Margin.Top + grid.Margin.Bottom;
            for (int r = 0; r < rowCount; r++)
                total += rowHeights[r];
            return total;
        }

        private static double MeasureStarCellMinimumHeight(UIElement starChild, double availableWidth)
        {
            var visibleGrid = FindVisibleDataGrid(starChild);
            if (visibleGrid == null)
            {
                // Estado vacío (sin DataGrid visible): medir la altura real completa del mensaje/botón vacío.
                starChild.Measure(new Size(availableWidth, double.PositiveInfinity));
                return Math.Max(DefaultStarRowMinHeight, starChild.DesiredSize.Height);
            }

            // Si hay un Grid interno (p. ej. encabezado de tarjeta Auto + fila '*' con el DataGrid),
            // sumar la altura real del encabezado envuelto más el mínimo cómodo para las filas del DataGrid.
            var innerGrid = FindInnerStarLayoutGrid(starChild);
            if (innerGrid != null)
            {
                double borderAllowance = 4d;
                if (starChild is Border cardBorder)
                    borderAllowance = cardBorder.BorderThickness.Top + cardBorder.BorderThickness.Bottom + cardBorder.Padding.Top + cardBorder.Padding.Bottom + cardBorder.Margin.Top + cardBorder.Margin.Bottom;

                double innerWidth = Math.Max(0d, availableWidth - (starChild is Border b ? b.BorderThickness.Left + b.BorderThickness.Right + b.Padding.Left + b.Padding.Right + b.Margin.Left + b.Margin.Right : 0d));
                return borderAllowance + MeasureRequiredGridHeight(innerGrid, innerWidth);
            }

            return DefaultStarRowMinHeight;
        }

        private static DataGrid FindVisibleDataGrid(DependencyObject root)
        {
            if (root == null) return null;
            if (root is UIElement ui && ui.Visibility != Visibility.Visible) return null;
            if (root is DataGrid dg) return dg;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var found = FindVisibleDataGrid(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        private static Grid FindInnerStarLayoutGrid(DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is DataGrid) return null;
                if (child is Grid g && g.RowDefinitions.Count > 1) return g;
                var nested = FindInnerStarLayoutGrid(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private static Grid FindPageRootGrid(DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Grid grid && grid.RowDefinitions.Count > 0)
                    return grid;

                var nested = FindPageRootGrid(child);
                if (nested != null)
                    return nested;
            }
            return null;
        }
    }

    /// <summary>
    /// Barra adaptable de dos zonas (bloque principal a la izquierda y acciones/contadores a la derecha).
    /// Si el ancho disponible permite que el bloque principal conserve al menos MinimumPrimaryWidth,
    /// los coloca en la misma fila; de lo contrario, apila las acciones debajo a ancho completo.
    /// </summary>
    public sealed class AdaptiveBar : Panel
    {
        private double measuredPrimaryNaturalWidth;

        public double Gap { get; set; } = 16;
        public double RowGap { get; set; } = 10;
        public double MinimumPrimaryWidth { get; set; } = 240;

        private void ResolveSlots(out UIElement primary, out UIElement secondary, List<UIElement> extras)
        {
            primary = null;
            secondary = null;
            var visible = new List<UIElement>(InternalChildren.Count);
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                if (child != null && child.Visibility != Visibility.Collapsed)
                    visible.Add(child);
            }
            if (visible.Count == 0)
                return;
            if (visible.Count == 1)
            {
                primary = visible[0];
                return;
            }

            if (DockPanel.GetDock(visible[0]) == Dock.Right && DockPanel.GetDock(visible[1]) != Dock.Right)
            {
                secondary = visible[0];
                primary = visible[1];
            }
            else
            {
                primary = visible[0];
                secondary = visible[1];
            }

            for (int i = 2; i < visible.Count; i++)
                extras.Add(visible[i]);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var extras = new List<UIElement>();
            UIElement primary, secondary;
            ResolveSlots(out primary, out secondary, extras);
            if (primary == null)
                return new Size(0, 0);

            double width = double.IsInfinity(availableSize.Width) ? 1000d : Math.Max(0d, availableSize.Width);
            if (secondary == null)
            {
                primary.Measure(new Size(width, double.PositiveInfinity));
                measuredPrimaryNaturalWidth = primary.DesiredSize.Width;
                double singleHeight = primary.DesiredSize.Height;
                for (int i = 0; i < extras.Count; i++)
                {
                    extras[i].Measure(new Size(width, double.PositiveInfinity));
                    singleHeight += RowGap + extras[i].DesiredSize.Height;
                }
                return new Size(double.IsInfinity(availableSize.Width) ? primary.DesiredSize.Width : width, singleHeight);
            }

            primary.Measure(new Size(width, double.PositiveInfinity));
            measuredPrimaryNaturalWidth = primary.DesiredSize.Width;
            secondary.Measure(new Size(width, double.PositiveInfinity));

            double requiredPrimary = Math.Min(measuredPrimaryNaturalWidth, MinimumPrimaryWidth);
            double remainingForPrimary = width - Gap - secondary.DesiredSize.Width;

            double totalHeight;
            if (remainingForPrimary >= requiredPrimary && secondary.DesiredSize.Width <= width)
            {
                primary.Measure(new Size(remainingForPrimary, double.PositiveInfinity));
                totalHeight = Math.Max(primary.DesiredSize.Height, secondary.DesiredSize.Height);
            }
            else
            {
                totalHeight = primary.DesiredSize.Height + RowGap + secondary.DesiredSize.Height;
            }

            for (int i = 0; i < extras.Count; i++)
            {
                extras[i].Measure(new Size(width, double.PositiveInfinity));
                totalHeight += RowGap + extras[i].DesiredSize.Height;
            }

            double desiredWidth = double.IsInfinity(availableSize.Width)
                ? measuredPrimaryNaturalWidth + Gap + secondary.DesiredSize.Width
                : width;
            return new Size(desiredWidth, totalHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var extras = new List<UIElement>();
            UIElement primary, secondary;
            ResolveSlots(out primary, out secondary, extras);
            if (primary == null)
                return new Size(finalSize.Width, 0);

            double width = Math.Max(0d, finalSize.Width);
            double y = 0d;

            if (secondary == null)
            {
                double ph = primary.DesiredSize.Height;
                primary.Arrange(new Rect(0, 0, width, ph));
                y = ph;
            }
            else
            {
                double secW = secondary.DesiredSize.Width;
                double remaining = width - Gap - secW;
                double naturalPrimary = measuredPrimaryNaturalWidth > 0 ? measuredPrimaryNaturalWidth : primary.DesiredSize.Width;
                double requiredPrimary = Math.Min(naturalPrimary, MinimumPrimaryWidth);

                if (remaining >= requiredPrimary && secW <= width)
                {
                    double rowHeight = Math.Max(primary.DesiredSize.Height, secondary.DesiredSize.Height);
                    double py = AlignOffset(primary, rowHeight, primary.DesiredSize.Height);
                    double sy = AlignOffset(secondary, rowHeight, secondary.DesiredSize.Height);
                    primary.Arrange(new Rect(0, py, remaining, primary.DesiredSize.Height));
                    secondary.Arrange(new Rect(width - secW, sy, secW, secondary.DesiredSize.Height));
                    y = rowHeight;
                }
                else
                {
                    double ph = primary.DesiredSize.Height;
                    primary.Arrange(new Rect(0, 0, width, ph));
                    y = ph + RowGap;
                    double sh = secondary.DesiredSize.Height;
                    double stackedSecondaryWidth = secondary is FrameworkElement sfe && sfe.HorizontalAlignment == HorizontalAlignment.Right
                        ? width
                        : Math.Min(width, secondary.DesiredSize.Width);
                    secondary.Arrange(new Rect(0, y, stackedSecondaryWidth, sh));
                    y += sh;
                }
            }

            for (int i = 0; i < extras.Count; i++)
            {
                y += RowGap;
                double eh = extras[i].DesiredSize.Height;
                extras[i].Arrange(new Rect(0, y, width, eh));
                y += eh;
            }

            return new Size(finalSize.Width, y);
        }

        private static double AlignOffset(UIElement element, double rowHeight, double childHeight)
        {
            var fe = element as FrameworkElement;
            if (fe != null)
            {
                if (fe.VerticalAlignment == VerticalAlignment.Top) return 0d;
                if (fe.VerticalAlignment == VerticalAlignment.Bottom) return Math.Max(0d, rowHeight - childHeight);
            }
            return Math.Max(0d, (rowHeight - childHeight) / 2.0);
        }
    }

    // Equal-width cards/fields, skipping collapsed elements and leaving no empty gutter at intermediate window sizes.
    public sealed class ResponsivePanel : Panel
    {
        public int ColumnsLimit { get; set; } = 2;
        public double MinimumItemWidth { get; set; } = 310;
        public double Gap { get; set; } = 22;
        /// <summary>Reparte los elementos sin dejar uno solo en el último renglón: cuatro tarjetas van en 4, 2+2 o una por renglón, nunca 3+1.</summary>
        public bool AvoidOrphan { get; set; }
        private int Columns(double width, int count)
        {
            var columns = Math.Max(1, Math.Min(ColumnsLimit, (int)((width + Gap) / (MinimumItemWidth + Gap))));
            while (AvoidOrphan && columns > 2 && count > columns && count % columns == 1) columns--;
            return columns;
        }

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

            var columns = Columns(width, visible.Count);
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

            int columns = Columns(finalSize.Width, visible.Count);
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
