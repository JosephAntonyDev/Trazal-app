using System.Windows;

namespace Trazal.Desktop
{
    /// <summary>Las columnas de una tabla no heredan los datos de la pantalla; este puente se los presta.</summary>
    public sealed class BindingProxy : Freezable
    {
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy));
        public object Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
        protected override Freezable CreateInstanceCore() => new BindingProxy();
    }
}
