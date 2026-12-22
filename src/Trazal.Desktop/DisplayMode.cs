using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Trazal.Desktop
{
    /// <summary>
    /// Modo ligero para equipos con poca memoria o sin buena tarjeta gráfica: dibuja con el procesador
    /// y quita las sombras. La información y las funciones son las mismas.
    /// La elección pertenece al equipo: no viaja en respaldos ni cambia al entrar a otra cuenta.
    /// </summary>
    public static class DisplayMode
    {
        public const string FileName = "pantalla.txt";
        public const string Automatic = "Automático";
        public const string Light = "Activado";
        public const string Full = "Desactivado";
        public static readonly string[] Options = { Automatic, Light, Full };
        private const ulong LowMemoryBytes = 4608UL * 1024 * 1024;
        private const string ShadowKey = "PopupShadow";
        // Se evalúa una sola vez, antes de cambiar la forma de dibujar.
        private static readonly Lazy<bool> WeakComputer = new Lazy<bool>(() => NeedsLight(RenderCapability.Tier >> 16, PhysicalMemory(), SystemParameters.IsRemoteSession));
        private static string settingPath;

        public static string Current { get; private set; } = Automatic;
        public static bool IsLight => Current == Light || (Current == Automatic && WeakComputer.Value);

        /// <summary>Lee la elección guardada en este equipo y la aplica antes de mostrar la ventana.</summary>
        public static void Load(string folder)
        {
            settingPath = Path.Combine(folder, FileName);
            try { if (File.Exists(settingPath)) Current = Normalize(File.ReadAllText(settingPath).Trim()); }
            catch (Exception ex) { AppErrors.Log(ex, "modo ligero"); }
            Apply();
        }

        public static void Change(string option)
        {
            Current = Normalize(option);
            Apply();
            if (settingPath != null) File.WriteAllText(settingPath, Current);
        }

        public static string Normalize(string value) => Options.Contains(value) ? value : Automatic;

        /// <summary>Poca memoria, sin aceleración completa o escritorio remoto: ahí la tarjeta gráfica cuesta más de lo que ayuda.</summary>
        public static bool NeedsLight(int renderTier, ulong memoryBytes, bool remote)
            => renderTier < 2 || remote || (memoryBytes > 0 && memoryBytes <= LowMemoryBytes);

        private static void Apply()
        {
            RenderOptions.ProcessRenderMode = IsLight ? RenderMode.SoftwareOnly : RenderMode.Default;
            if (Application.Current != null) Application.Current.Resources[ShadowKey] = IsLight ? null : Shadow();
        }

        private static Effect Shadow()
        {
            var effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Opacity = 0.14, Color = Colors.Black };
            effect.Freeze();
            return effect;
        }

        private static ulong PhysicalMemory()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            return GlobalMemoryStatusEx(ref status) ? status.TotalPhysical : 0;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, MemoryLoad;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }
    }
}
