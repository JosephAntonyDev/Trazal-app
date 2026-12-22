using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace Trazal.Desktop
{
    /// <summary>
    /// Barra de lo ejecutado con una marca donde debería ir según el programa.
    /// Usa los colores de la Curva S: verde lo ejecutado, azul lo programado.
    /// </summary>
    public sealed class PlanBar : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = Register(nameof(Value), typeof(double), 0d);
        public static readonly DependencyProperty PlanProperty = Register(nameof(Plan), typeof(double), double.NaN);
        private static readonly DependencyProperty FillProperty = Register("Fill", typeof(Brush), null);
        private static readonly DependencyProperty MarkProperty = Register("Mark", typeof(Brush), null);
        private static readonly DependencyProperty TrackProperty = Register("Track", typeof(Brush), null);
        private static readonly DependencyProperty RingProperty = Register("Ring", typeof(Brush), null);

        private static DependencyProperty Register(string name, System.Type type, object initial)
            => DependencyProperty.Register(name, type, typeof(PlanBar), new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));

        public PlanBar()
        {
            Height = 14;
            SetResourceReference(FillProperty, "SeriesEarned");
            SetResourceReference(MarkProperty, "SeriesPlanned");
            SetResourceReference(TrackProperty, "Line");
            SetResourceReference(RingProperty, "Surface");
        }

        /// <summary>Porcentaje ejecutado, de 0 a 100.</summary>
        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        /// <summary>Porcentaje programado, de 0 a 100. Sin valor (NaN) no se dibuja la marca.</summary>
        public double Plan { get => (double)GetValue(PlanProperty); set => SetValue(PlanProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            const double overhang = 3, mark = 3;
            double width = ActualWidth, height = ActualHeight - overhang * 2;
            if (width < mark || height <= 0) return;
            var track = new RectangleGeometry(new Rect(0, overhang, width, height), height / 2, height / 2);
            dc.DrawGeometry((Brush)GetValue(TrackProperty), null, track);
            if (Value > 0)
            {
                // Recortar con la pista mantiene redondeado el inicio aunque el avance sea mínimo.
                dc.PushClip(track);
                dc.DrawRoundedRectangle((Brush)GetValue(FillProperty), null, new Rect(0, overhang, System.Math.Max(3, width * System.Math.Min(100, Value) / 100), height), Value < 100 ? 2 : 0, 2);
                dc.Pop();
            }
            if (double.IsNaN(Plan)) return;
            var x = System.Math.Max(0, System.Math.Min(width - mark, width * System.Math.Max(0, System.Math.Min(100, Plan)) / 100 - mark / 2));
            // Un borde del color del fondo separa la marca cuando cae sobre lo ejecutado.
            dc.DrawRectangle((Brush)GetValue(RingProperty), null, new Rect(x - 2, overhang, mark + 4, height));
            dc.DrawRoundedRectangle((Brush)GetValue(MarkProperty), null, new Rect(x, 0, mark, ActualHeight), 1.5, 1.5);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : FrameworkElementAutomationPeer
        {
            public Peer(PlanBar owner) : base(owner) { }
            protected override string GetClassNameCore() => nameof(PlanBar);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        }
    }
}
