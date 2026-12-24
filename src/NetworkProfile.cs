using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Lazo
{
    /// <summary>
    /// Perfil que Windows da a la red conectada. Las reglas de firewall de Lazo solo valen en redes Privadas: en una Pública,
    /// Windows descarta las invitaciones, los mensajes y los archivos que llegan, sin avisar a nadie.
    /// </summary>
    internal static class NetworkProfile
    {
        public const string Warning = "Windows tiene esta red como Pública y puede bloquear lo que te envían (invitaciones, mensajes, archivos). Si es una red de confianza, cámbiala a Privada.";
        private const int Connected = 1, CategoryPublic = 0;
        private static readonly Guid ListManager = new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

        /// <summary>
        /// Si alguna red conectada está como Pública; null si Windows no lo dice. Tarda: llamar fuera del hilo de interfaz.
        /// </summary>
        public static bool? AnyPublic()
        {
            object manager = null, networks = null;
            try
            {
                manager = Activator.CreateInstance(Type.GetTypeFromCLSID(ListManager));
                networks = Call(manager, "GetNetworks", Connected);
                bool any = false;
                foreach (object network in (IEnumerable)networks)
                {
                    try { if (Convert.ToInt32(Call(network, "GetCategory")) == CategoryPublic) any = true; }
                    finally { Release(network); }
                }
                return any;
            }
            catch (Exception ex) { DiagLog.Error("perfil de red: Windows no lo informó", ex); return null; }
            finally { Release(networks); Release(manager); }
        }

        /// <summary>Abre la página de Configuración donde se cambia el perfil.</summary>
        public static void OpenSettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:network-status") { UseShellExecute = true }); }
            catch (Exception ex) { DiagLog.Error("perfil de red: no se pudo abrir Configuración", ex); }
        }

        private static object Call(object target, string name, params object[] arguments)
        {
            return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, arguments);
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }
    }
}
