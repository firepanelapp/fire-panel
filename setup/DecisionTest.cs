using System;
using A=DriverPlan.Action;
class Matrix {
 static int bad,checks;
 static void Check(bool ok,string label) { checks++;if(!ok){bad++;Console.WriteLine("FAIL "+label);} }
 static int Main(){
 string[] services={"usbser","USBSer","WinUSB","WINUSB","other","",null};
 for(int j=0;j<services.Length;j++)for(int m=0;m<64;m++){
   Func<int,bool> flag=i=>(m&(1<<i))!=0;
   bool removing=flag(0), owner=flag(1), present=flag(2), mark=flag(3), foreign=flag(4), busy=flag(5);
   bool serial=j<2, win=j==2||j==3, unknown=j==4;
   A expected=A.Hold;
   if(removing){
    if(!owner)expected=A.Leave;
    else if(present){
     if(foreign||unknown||(serial&&!mark))expected=A.Leave;
     else if(!busy)expected=A.Restore;
    }
   } else if(present&&!foreign){
     if(win&&mark)expected=A.Leave;
     else if(!busy&&((serial&&!mark)||(owner&&!unknown)))expected=A.Direct;
   }
   var actual=DriverPlan.Decide(removing,owner,present,services[j],mark,foreign,busy);
   Check(expected==actual,"service="+j+" mask="+m+" expected="+expected+" got="+actual);
   Check(DriverPlan.Port(owner,present,services[j])==(owner&&present&&win),"port service="+j+" mask="+m);
 }
 const string start="<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">";
 const string path=@"C:\Program Files\Fire Panel Reset\PortHelper.exe";
 string action="<Exec><Command>"+path+"</Command><Arguments>--wait</Arguments></Exec>";
 string xml=start+"<Actions>"+action+"</Actions></Task>";
 Check(DriverPlan.MatchesPort(xml,path),"exact");
 foreach(string x in new[]{xml.Replace(path,"other"),xml.Replace("--wait","--check"),xml.Replace(action,action+action),"",xml.Replace("Actions","Other"),"<!DOCTYPE Task>"+xml})
    Check(!DriverPlan.MatchesPort(x,path),"reject wrong task");
 foreach(string b in new[]{"true","false","0","1"," false ","invalid"})
    Check(DriverPlan.TaskOn(start+"<Settings><Enabled>"+b+"</Enabled></Settings></Task>")==(b=="true"||b=="1"),"enabled="+b);
 Check(DriverPlan.TaskOn(xml),"omitted default");
 Check(!DriverPlan.TaskOn("<other/>"),"unrecognized document");
 Check(!DriverPlan.TaskOn("bad xml"),"malformed document");
 Check(!DriverPlan.MatchesPort(xml.Replace("</Command>","</Command><Command>other</Command>"),path),"duplicate command");
 Check(!DriverPlan.MatchesPort(xml.Replace("<Exec>","<x:Exec xmlns:x='urn:other'>").Replace("</Exec>","</x:Exec>"),path),"foreign Exec");
 Console.WriteLine(checks+" checks, "+bad+" discrepancies");return bad==0?0:1;
 }
}
