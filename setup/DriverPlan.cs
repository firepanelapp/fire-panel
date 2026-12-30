using System;
using Microsoft.Win32;

// Pure decision logic. Nothing here opens a device, so all of it can be tried without one.
internal static class DriverPlan
{
    internal static bool Port(bool admin,bool attached,string service){
        return admin && attached && Same(service,"WinUSB");
    }
    static bool Same(string a,string b){ return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
    static System.Xml.XmlDocument Read(string xml,out System.Xml.XmlNamespaceManager ns)
    {
        var doc=new System.Xml.XmlDocument { XmlResolver=null };
        var settings=new System.Xml.XmlReaderSettings { DtdProcessing=System.Xml.DtdProcessing.Prohibit, MaxCharactersInDocument=131072 };
        using(var reader=System.Xml.XmlReader.Create(new System.IO.StringReader(xml.Trim()),settings)) doc.Load(reader);
        ns=new System.Xml.XmlNamespaceManager(doc.NameTable); ns.AddNamespace("t","http://schemas.microsoft.com/windows/2004/02/mit/task"); return doc;
    }
    internal static bool MatchesPort(string xml,string path)
    {
        try {
            System.Xml.XmlNamespaceManager ns; var doc=Read(xml,out ns);
            // exactly one action, with exactly one program and one argument
            var all=doc.SelectNodes("/t:Task/t:Actions/*",ns); var exec=doc.SelectNodes("/t:Task/t:Actions/t:Exec",ns);
            if(all.Count!=1 || exec.Count!=1)return false;
            var cmd=exec[0].SelectNodes("t:Command",ns); var arg=exec[0].SelectNodes("t:Arguments",ns);
            return cmd.Count==1 && arg.Count==1 && Same(cmd[0].InnerText,path) && arg[0].InnerText=="--wait";
        } catch(System.Xml.XmlException){return false;}
    }
    // Is this task switched on? Windows leaves the line out when it is. A task somebody switched off stays off.
    internal static bool TaskOn(string xml)
    {
        try
        {
            System.Xml.XmlNamespaceManager ns; var doc=Read(xml,out ns); if(doc.SelectSingleNode("/t:Task",ns)==null)return false; var n=doc.SelectSingleNode("/t:Task/t:Settings/t:Enabled",ns); if(n==null)return true;
            string v=n.InnerText.Trim(); return Same(v,"true") || v=="1";
        }
        catch(System.Xml.XmlException){return false;}
    }

    // Leave: nothing to do. Hold: it cannot be done now. Direct: to WinUSB. Restore: back to the serial driver.
    internal enum Action { Leave, Direct, Restore, Hold }
    // owned: this setup switched the driver, or began to. ownGuid: Fire Panel's own mark is on the device. otherGuids: somebody else's.
    internal static Action Decide(bool remove,bool owned,bool connected,string service,bool ownGuid,bool otherGuids,bool busy)
    {
        bool direct=Same(service,"WinUSB"), serial=Same(service,"usbser"), none=String.IsNullOrEmpty(service);
        if (remove)
        {
            if (!owned) return Action.Leave;                                      // it was like this before Fire Panel came
            if (!connected) return Action.Hold;
            if (otherGuids || !(direct || serial || none)) return Action.Leave;    // somebody else chose another driver since then, so that is theirs
            if (serial && !ownGuid) return Action.Leave;                          // already back
            return busy ? Action.Hold : Action.Restore;                           // also out of a switch that ended halfway
        }
        if (!connected || otherGuids) return Action.Hold;
        if (direct && ownGuid) return Action.Leave;
        if (busy) return Action.Hold;
        if (serial && !ownGuid) return Action.Direct;
        return owned && (direct || serial || none) ? Action.Direct : Action.Hold;    // a switch of ours that ended halfway is finished
    }
}
