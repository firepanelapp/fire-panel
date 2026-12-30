// An original, periodic flame field for Fire Panel. No files, network, threads or graphics context.
// The rising fuel, hot front and distant glow are sampled in separate moving flow fields.
using System;
using System.Runtime.CompilerServices;
namespace PanelApp {
 public sealed class FlameLayer {
    const int N=512, Mask=511;
    public const double Period=24.0;
    readonly int w,h,nx,ny,step;
    readonly float[] field=new float[N*N], heat;
    readonly int[] lut=new int[2048];
    readonly float[] sparks=new float[64*6];
    readonly float[] taper;
    static float Unit(float n){return n<0?0:(n>1?1:n);}
    static float Smooth(float n){n=Unit(n);return n*n*(3-2*n);}
    static float Lerp(float a,float b,float t){return a+(b-a)*t;}
    static int Mix(int a,int b,float t){
        return ((int)Lerp((a>>16)&255,(b>>16)&255,t)<<16)|
            ((int)Lerp((a>>8)&255,(b>>8)&255,t)<<8)|(int)Lerp(a&255,b&255,t);
    }
    public FlameLayer(int width,int height,int seed) {
        if(width<1 || height<1 || width>2048 || height>2048)throw new ArgumentOutOfRangeException();
        w=width;h=height;step=height>85?2:1;
        nx=(width+step-1)/step+1;ny=(height+step-1)/step+1;
        heat=new float[nx*ny];taper=new float[nx];
        Random r=new Random(seed);
        float[] lattice=new float[256*256];float amp=1.0f;
        for(int g=8;g<=256;g*=2) {
            for(int i=0;i<g*g;i++)lattice[i]=(float)r.NextDouble()*2-1;
            for(int y=0;y<N;y++){
                float v=y*g/512f;int j=(int)v; v=Smooth(v-j);
                int ja=j*g,jb=((j+1)&(g-1))*g;
                for(int x=0;x<N;x++){
                    float u=x*g/512f;int i=(int)u,k=(i+1)&(g-1);u=Smooth(u-i);
                    field[y*N+x]+=amp*Lerp(Lerp(lattice[ja+i],lattice[ja+k],u),Lerp(lattice[jb+i],lattice[jb+k],u),v);
                }
            }
            amp*=.54f;
        }
        for(int i=0;i<sparks.Length;i++)sparks[i]=(float)r.NextDouble();
        for(int x=0;x<nx;x++){
            double fx=(double)x/(nx-1);taper[x]=(float)(Math.Pow(Math.Abs(2*fx-1),4)*.28+.12*Math.Cos(fx*11.2+.4));
        }
        int[] colors={0x000000,0x150200,0x330400,0x580900,0x891100,0xbb2100,0xe73900,0xff5603,0xff7407,0xff9415,0xffb52a,0xffce4d,0xffe681,0xfff6bc,0xfffce5};
        for(int i=0;i<lut.Length;i++){
            float p=i*(colors.Length-1)/2048f;
            lut[i]=Mix(colors[(int)p],colors[(int)p+1],p-(int)p);
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    float F(float x,float y){
        x+=4096;y+=4096;
        int i=(int)x,j=(int)y;float u=x-i,v=y-j;
        int a=(j&Mask)*N,b=((j+1)&Mask)*N, k=(i+1)&Mask;i&=Mask;
        return Lerp(Lerp(field[a+i],field[a+k],u),Lerp(field[b+i],field[b+k],u),v);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Fire(float q){
        // Thin luminous reaction front on the outside of the darker fuel.
        float edge=Unit(1-Math.Abs(q-.22f)*4.2f);
        return .54f*Smooth((q+.09f)*2.7f)+.36f*edge*edge+.16f*Smooth(q+.46f);
    }
    public void Render(double seconds,int[] rgb){
        if(rgb==null || rgb.Length<w*h)throw new ArgumentException("RGB buffer is too small");
        double u=seconds/Period;u-=Math.Floor(u);
        float clock=(float)(u*N);
        float scaleX=480f*step/w,scaleY=(h<85?84:320f)*step/h;
        int m=0;
        for(int j=0;j<ny;j++){
            float z=(ny-2-j)*scaleY;
            float y=320-z;
            float ay=y*.85f+clock*2,by=y*1.26f+clock*3;
            float top=Smooth((320-z)/82f), fade=Smooth((220-z)/180f);
            if(h<85)top=Smooth((84-z)/22f);
            for(int i=0;i<nx;i++){
                float x=i*scaleX;
                float swirl=F(x*.88f,ay*.5f);
                float push=F(x*1.62f+119,ay+97);
                float bend=F(x*3.1f+swirl*25,by+52);
                float a=x+23*swirl+10*push+3.7f*bend;
                float b=y-13*push-6*bend;
                float f=F(a*1.62f+21,b*.75f+clock*2);
                float g=F(a*2.85f-18*f,b*1.32f+clock*3+271);
                float v=F(a*5.4f+12*g,b*2.15f+clock*5);
                float plume=.40f+taper[i]+.58f*f+.22f*g+.11f*v-.0069f*z;
                float front=Fire(plume)*(.56f+.35f*fade+.19f*push);
                float far=.44f+.6f*F(x+swirl*25+170,y*.53f+clock+196)+.18f*push+.19f*f-.0047f*z;
                float back=Fire(far)*.65f;
                float crown=F(x*2.25f-push*34+250,b*.71f+clock*2+157)+.26f*bend;
                float near=Fire(crown*.76f+.38f-.014f*z+.21f*g);
                float baseHeat=.14f*fade+.07f*Unit(1-z/190)+.036f;
                float veil=Smooth((105-z+24*f)/92f);
                float fire=baseHeat+front+back*(1-.70f*front);
                float close=near*(.78f+.23f*f)+.16f*v+.11f+fire*.27f;
                float value=Lerp(fire,close,veil);
                heat[m++]=top*Unit(value*.68f);
            }
        }
        for(int n=0;n<sparks.Length;n+=6){
            double t=u*(2+(int)(sparks[n]*4))+sparks[n+1];t-=Math.Floor(t);
            float life=(float)t;
            double wave=life*10+sparks[n+2]*6.28;
            float px=(float)(w*sparks[n+3]+(12*Math.Sin(wave)+5*Math.Cos(wave*2))*(.3f+life))/step;
            float py=(h-1)*(1-life*(.32f+.66f*sparks[n+4]))/step;
            int k=(int)px,l=(int)py;
            float strength=(.55f+.74f*sparks[n+5])*Smooth(life*6)*Smooth((1-life)*3);
            int range=step==1?4:2;
            for(int j=Math.Max(0,l-range);j<=Math.Min(ny-1,l+range);j++)
                for(int i=Math.Max(0,k-range);i<=Math.Min(nx-1,k+range);i++){
                    float dy=(j-py)*step, dx=(i-px)*step+dy*.22f;
                    float d=dx*dx+dy*dy*.55f;
                    heat[j*nx+i]+=strength/(1+2.4f*d);
                }
        }
        int p=0;
        for(int y=0;y<h;y++){
            int j=(y/step)*nx;float fy=step==1?0:(y&1)*.5f;
            for(int x=0;x<w;x++){
                int i=j+x/step;
                float c=Lerp(heat[i],heat[i+nx],fy);
                if(step==2&&(x&1)!=0)c=(c+Lerp(heat[i+1],heat[i+1+nx],fy))*.5f;
                rgb[p++]=lut[(int)(2047*Unit(c))];
            }
        }
    }
 }
}
