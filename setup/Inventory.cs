using System;
using System.Collections.Generic;
using System.Linq;

// One reviewed inventory for building, inspection and the offline trial.
public static class FirePanelInventory
{
    public static string[] Names() {
        return new[] {
            "app/Fire Panel.exe", "app/Fire Panel Remote.exe", "app/PanelApp.exe", "app/remote.ico",
            "app/settings.ini", "app/Flame credits.md", "app/Credits and licenses.txt",
            "app/Apache License 2.0.txt", "app/GNU GPL 2.0.txt", "app/GNU LGPL 2.1.txt", "app/fire.loop",
            "sensors/SensorHelper.exe", "sensors/SensorHelper.exe.config", "sensors/BlackSharp.Core.dll",
            "sensors/DiskInfoToolkit.dll", "sensors/HidSharp.dll", "sensors/LibreHardwareMonitorLib.dll",
            "sensors/RAMSPDToolkit-NDD.dll", "sensors/System.Buffers.dll", "sensors/System.Memory.dll",
            "sensors/System.Numerics.Vectors.dll", "sensors/System.Runtime.CompilerServices.Unsafe.dll",
            "frames/FrameHelper.exe", "reset/FirePanelReset.exe", "port/PortHelper.exe", "app/Mozilla Public License 2.0.txt", "app/License of Fire Panel.txt"
        };
    }
    public static void Require(string[] names) {
        var required = Names();
        if (!required.OrderBy(s=>s,StringComparer.Ordinal).SequenceEqual(names.OrderBy(s=>s,StringComparer.Ordinal)))
            throw new InvalidOperationException("Missing: " + String.Join(", ",required.Except(names)) +
                ". Unexpected or repeated: " + String.Join(", ",names.Except(required).Concat(names.GroupBy(n=>n).Where(g=>g.Count()>1).Select(g=>g.Key))));
    }
}
