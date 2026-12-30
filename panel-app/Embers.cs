using System;
namespace PanelApp {
 public struct Dot { public float X,Y,Size,Heat; }
 public sealed class Embers {
  readonly int w,h,count; readonly uint salt;
  public Embers(int width,int height,int count,int seed) { w=width; h=height; this.count=count; salt=unchecked((uint)seed); }
  static double R(uint seed) {
   unchecked { seed ^= seed >> 16; seed *= 0x7feb352du; seed ^= seed >> 15; seed *= 0x846ca68bu; seed ^= seed >> 16; }
   return seed / 4294967296.0;
  }
  static double Smooth(double v) { v=Math.Max(0,Math.Min(1,v)); return v*v*(3-2*v); }
  // Stable independent tracks. A new seed is only visible after its predecessor has faded out.
  public int Fill(double seconds,Dot[] output) {
   if(count<=0 || output==null || double.IsNaN(seconds) || double.IsInfinity(seconds)) return 0;
   int n=Math.Min(count,output.Length);
   for(int i=0;i<n;i++) {
    uint track=salt ^ unchecked((uint)(i+1)*2654435761u);
    double period=((h-20)/27.0+R(track)*2.4)*(i%2==0?1:0.8), clock=seconds/period+R(track^593u);
    double generation=Math.Floor(clock), age=clock-generation;
    uint id=unchecked(track+((uint)(long)generation)*2246822519u);
    double p=6.2831853*R(id^1), q=6.2831853*R(id^2), r=i%2==0 ? 0.62+0.38*R(id^3) : 0.30*R(id^3);      // half of them large, half small
    double start=h-2-20*R(id^4), top=i%2==0 ? -0.10*h : h*(0.12+0.33*R(id^5));      // the large ones leave over the upper edge, the small ones burn out on the way
    double rise=age*(1.16-0.16*age);
    double x=28+(w-56)*R(id^6)+12*Math.Sin(7*age+p)+5*Math.Sin(14*age+q)+7*Math.Sin(0.88*seconds+0.005*start);
    double y=start+(top-start)*rise+2*Math.Sin(12*age+p);
    double fade=Smooth((age-0.02)*18)*(i%2==0 ? Smooth((0.99-age)*20) : Smooth((0.97-age)*2.6));
    double glint=0.89+0.074*Math.Sin(6.4*seconds+p)+0.036*Math.Sin(11.2*seconds+q);
    output[i]=new Dot{X=(float)x,Y=(float)y,Size=(float)(1+0.97*r*(i%2==0 ? 1 : 1-0.23*age)),Heat=(float)((155+90*r)*fade*glint)};
   }
   return n;
  }
 }
}

