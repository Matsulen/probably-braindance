using System;
using UnityEngine;
using static BraindanceExpansion.RoughCutSession;
using ColorPixel = UnityEngine.Color32;

namespace BraindanceExpansion
{
    // One reusable point-filtered surface. Coordinates start at top left.
    internal sealed class RoughCutScreen
    {
        internal readonly ColorPixel[] Pixels = new ColorPixel[Width * Height];
        private static ColorPixel C(int rgb) => new ColorPixel((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        private static readonly ColorPixel Ink=C(0x201e24), Screen=C(0x292234), Edge=C(0x181a19),
            Case=C(0xc4c4b0), Rim=C(0xdedbc0), Wall=C(0x53585c), Shade=C(0x79746e),
            Steel=C(0xa8aea5), Deep=C(0x393444), Grid=C(0x41384a), Paper=C(0xeee9cd),
            Good=C(0x9cdb73), Warn=C(0xf0b56f), Hot=C(0xfff09b), Red=C(0xb6594b);
        private static readonly ColorPixel[] Channel={ C(0x82d8c5), C(0xe7c879), C(0xf18766) };
        private static readonly ColorPixel[] Shadow={ C(0x477e79), C(0x8a7351), C(0x97594f) };

        private void Dot(int x,int y,ColorPixel c) => Pixels[(Height-1-y)*Width+x]=c;
        private void Rect(int x,int y,int w,int h,ColorPixel c)
        {
            for(int j=0;j<h;j++)
            {
                int p=(Height-1-y-j)*Width+x;
                for(int i=0;i<w;i++) Pixels[p+i]=c;
            }
        }
        private void Box(int x,int y,int w,int h,ColorPixel c,int bevel=2)
        {
            Rect(x,y+bevel,w,h-2*bevel,c);
            for(int j=0;j<bevel;j++)
            {
                int d=bevel-j;
                Rect(x+d,y+j,w-2*d,1,c);
                Rect(x+d,y+h-1-j,w-2*d,1,c);
            }
        }
        private void Line(int x,int y,int u,int v,ColorPixel col,int weight=1)
        {
            int span=Math.Max(1,Math.Max(Math.Abs(x-u),Math.Abs(y-v)));
            for(int j=0;j<=span;j++) Rect(x+(u-x)*j/span,y+(v-y)*j/span,weight,weight,col);
        }
        private void Circle(int x,int y,int r,ColorPixel c)
        {
            for(int j=-r;j<=r;j++)
            {
                int d=(int)Math.Sqrt(r*r-j*j);
                Rect(x-d,y+j,2*d+1,1,c);
            }
        }
        private void Key(int x,int y,int w,int h,ColorPixel color)
        {
            Box(x,y,w,h,Ink,3); Box(x+1,y+1,w-2,h-2,Shade);
            Box(x+2,y+1,w-4,h-5,color);
            Rect(x+4,y+1,w-8,1,Rim);
        }
        private void Screw(int x,int y)
        {
            Circle(x,y+1,3,Rim); Circle(x,y,3,Shade); Circle(x,y,2,Steel);
            Line(x-1,y+1,x+1,y-1,Wall);
        }
        private void Tick(int x,int y,ColorPixel c)
        {
            Line(x-6,y,x-2,y+4,c,2);Line(x-2,y+4,x+6,y-5,c,2);
        }
        private void Scissors(int x,int y,ColorPixel c,ColorPixel bg)
        {
            for(int sign=-1;sign<=1;sign+=2)
            {
                Circle(x+sign*4,y+5,3,c); Circle(x+sign*4,y+5,1,bg);
                Line(x+sign*3,y+3,x-sign*6,y-6,c,2);
            }
            Rect(x,y,2,2,bg);
        }
        internal void Icon(int channel,int x,int y,ColorPixel c,ColorPixel bg)
        {
            switch(channel)
            {
                case 0:
                    Rect(x-9,y-2,5,6,c);
                    for(int n=0;n<6;n++) Rect(x-6+n,y-2-n,1,6+2*n,c);
                    for(int n=0;n<2;n++)
                    {
                        int a=x+2+n*3, d=2+n*3;
                        Line(a,y-d,a+2,y-d+2,c); Rect(a+2,y-d+2,1,2*d-2,c);
                        Line(a+2,y+d-1,a,y+d+1,c);
                    }
                    break;
                case 1:
                    for(int n=-6;n<=6;n++)
                    {
                        int d=10-Math.Abs(n)*Math.Abs(n)/5;
                        Rect(x-d,y+n,2*d+1,1,c);
                    }
                    Circle(x,y,5,bg); Circle(x,y,3,c);Rect(x+1,y-3,2,2,bg);
                    break;
                default:
                    Circle(x,y+4,5,c); Rect(x-3,y-7,7,11,c);Box(x-3,y-10,7,7,c);
                    Rect(x-1,y-8,3,11,bg);Circle(x,y+4,3,bg);
                    Rect(x,y-3,1,8,c); Circle(x,y+4,2,c);
                    for(int n=0;n<3;n++) Rect(x+5,y-7+n*4,4-n%2*2,1,c);
                    break;
            }
        }
        private void Shell(Hit hover, int speed)
        {
            Array.Clear(Pixels,0,Pixels.Length);
            Box(0,0,Width,Height,Edge,10);
            Box(2,2,Width-4,Height-4,Shade,9);
            Box(2,2,Width-5,Height-8,Case,8);
            Rect(11,2,Width-22,1,Rim); Rect(2,11,1,Height-24,Rim);
            Screw(11,12); Screw(11,266); Screw(428,266);
            // Twin reels beside the engraved title.
            Box(21,9,35,20,Wall,4);
            Box(22,10,33,18,Screen,3);
            for(int n=0;n<2;n++)
            {
                int x=31+n*14;
                Circle(x,18,6,Steel);Circle(x,18,4,Wall); Circle(x,18,1,Case);
                Rect(x-2,12,4,1,Rim);
            }
            Rect(31,24,15,1,Steel);
            Key(SpeedX,SpeedY,SpeedWidth,SpeedHeight,hover==Hit.Speed ? Hot : speed==2 ? Good : Steel);
            Box(293,8,94,22,Shade,3);Box(294,9,92,20,Screen,2);
            Rect(300,15,15,9,Steel);Rect(301,16,13,7,Screen);Rect(315,17,2,5,Steel);
            for(int j=0;j<3;j++) Rect(302+j*4,17,3,5,Good);
            Key(400,7,25,24,hover==Hit.Close ? Warn : Red);
            Line(407,13,416,22,Paper,2);Line(416,13,407,22,Paper,2);
            Box(9,33,422,173,Rim,7);Box(9,32,422,172,Shade,7);
            Box(10,33,420,171,Wall,6);Box(12,35,416,168,Ink,5);
            Box(10,207,420,57,Rim,5);Box(10,206,420,57,Shade,5);
            Box(11,207,418,55,Wall,4);
            Rect(303,210,1,48,Ink);Rect(304,210,1,48,Shade);
            for(int n=0;n<6;n++){Rect(24+n*5,267,3,2,Shade);Rect(386+n*5,267,3,2,Shade);}
            Rect(61,267,318,1,Steel);Rect(61,268,318,1,Rim);
        }
        private void Lane(RoughCutSession game,int i,int mx,int my)
        {
            var t=game.Tracks[i];
            int y=FirstRow+i*RowStep, cy=y+25;
            bool active=i==game.Selected, hot=mx>=14 && mx<426 && my>=y && my<y+RowHeight;
            var c=Channel[i];
            Box(14,y,412,RowHeight,active?c:hot?Steel:Wall);
            Box(15,y+1,410,RowHeight-2,Screen);
            Box(16,y+2,53,RowHeight-4,active?c:Deep);
            Icon(i,42,y+16,active?Screen:c,active?c:Deep);
            if(active) for(int j=0;j<5;j++) Rect(69+j,cy-4+j,1,9-2*j,c);
            Rect(383,y+5,1,41,Grid);
            for(int x=0;x<Samples;x+=12) Rect(WaveX+x,y+4,1,43,x%60==0?Grid:Deep);
            for(int j=-2;j<=2;j++) Rect(WaveX,cy+j*9,Samples,1,j==0?Wall:Deep);
            for(int x=0;x<Samples;x+=6) Rect(WaveX+x,y+3,1,x%30==0?3:1,Wall);
            int hovered=hot && active ? t.Gap(t.WaveColumn(mx-WaveX)) : -1;
            int begin=-1;
            for(int x=0;x<=Samples;x++)
            {
                int column=t.WaveColumn(x);
                int a=x==Samples ? 1 : t.Amplitude(column);
                if(a==0) { if(begin<0) begin=x; continue; }
                if(begin>=0)
                {
                    int left=WaveX+begin, w=x-begin;
                    bool over=t.Gap(t.WaveColumn(begin))==hovered;
                    var gapColor=over?Hot:active?Warn:Shade;
                    var fill=over?C(0x6a4940):active?C(0x47363a):Deep;
                    Rect(left,cy-18,w,37,fill);
                    Rect(left,cy,w,1,gapColor);
                    for(int j=0;j<37;j+=4)
                    {
                        Rect(left,cy-18+j,1,2,gapColor);
                        Rect(left+w-1,cy-18+j,1,2,gapColor);
                    }
                    // A gap crossing the wrap point can leave a one-pixel fragment.
                    int cap=Math.Min(5,w);
                    for(int j=0;j<2;j++)
                    {
                        int bx=j==0?left:left+w-cap;
                        Rect(bx,cy-18,cap,1,gapColor);Rect(bx,cy+18,cap,1,gapColor);
                    }
                    if(over && w>=17)
                    {
                        Rect(left+w/2-8,cy-8,17,18,fill);
                        Scissors(left+w/2,cy-1,Hot,fill);
                    }
                    begin=-1;
                }
                if(x==Samples) break;
                int px=WaveX+x;
                if(i==1 && column%4==3) { Dot(px,cy,Shadow[i]); continue; }
                if(i==2)
                {
                    int h=(int)Math.Round(Math.Sin(column*.105)*a);
                    Rect(px,Math.Min(cy,cy+h),1,Math.Abs(h)+1,Shadow[i]);
                    Rect(px,cy+h-1,1,3,c);
                    if(active) Dot(px,cy+h-1,Paper);
                    continue;
                }
                Rect(px,cy-a,1,2*a+1,Shadow[i]);
                int inner=active?a*3/4:a/2;
                Rect(px,cy-inner,1,inner*2+1,c);
                if(active && a>10) {Dot(px,cy-a,Paper);Dot(px,cy+a,Paper);}
            }
            if(t.Ready)
            {
                Circle(404,cy,13,Good);
                Tick(404,cy,Ink);
            }
            else if(!t.Trimmed)
            {
                Scissors(404,cy-4,active?Warn:Steel,Screen);
                for(int j=0;j<t.GapCount;j++) Rect(405-4*t.GapCount+j*8,cy+10,6,3,t.Cuts>j?Good:Wall);
            }
            else
            {
                int sign=t.Level<t.Target?1:-1;
                for(int j=0;j<2;j++)
                {
                    int xx=404+(j*8-4)*sign;
                    Line(xx-sign*3,cy-6,xx+sign*2,cy,Warn,2);
                    Line(xx+sign*2,cy,xx-sign*3,cy+6,Warn,2);
                }
            }
        }
        private void Controls(RoughCutSession game,Hit hover)
        {
            var t=game.Current;
            var c=Channel[game.Selected];
            if(!t.Trimmed)
            {
                Box(17,212,279,46,Ink,3); Box(18,213,277,44,Screen);
                Scissors(40,234,Warn,Screen);
                Rect(59,219,1,32,Wall);
                for(int j=0;j<t.GapCount;j++)
                {
                    int x=288-22*t.GapCount+22*j;
                    Box(x,226,18,18,j<t.Cuts?Good:Shade);
                    if(j<t.Cuts) Tick(x+8,234,Screen);
                    else Rect(x+2,228,14,14,Screen);
                }
            }
            else
            {
                Circle(DialX,DialY,24,Ink);
                for(int j=0;j<=Steps;j+=2)
                {
                    var a=(j/(double)Steps-.5)*1.5*Math.PI;
                    int x=DialX+(int)Math.Round(Math.Sin(a)*21), y=DialY-(int)Math.Round(Math.Cos(a)*21);
                    Rect(x-1,y-1,2,2,t.InRange(j)?Good:Steel);
                }
                if (t.Tolerance == 0 && (t.Target & 1) != 0)
                {
                    double a=(t.Target/(double)Steps-.5)*1.5*Math.PI;
                    Rect(DialX-1+(int)Math.Round(Math.Sin(a)*21), DialY-1-(int)Math.Round(Math.Cos(a)*21), 2,2,Good);
                }
                Circle(DialX,DialY+1,18,Shade);
                Circle(DialX,DialY-1,17,hover==Hit.Dial?Paper:Case);
                Circle(DialX,DialY,14,Wall); Circle(DialX,DialY,12,Deep);
                var angle=(t.Level/(double)Steps-.5)*1.5*Math.PI;
                Line(DialX-1,DialY-1,DialX-1+(int)Math.Round(Math.Sin(angle)*15),
                    DialY-1-(int)Math.Round(Math.Cos(angle)*15),t.Ready?Good:c,3);
                for(int j=0;j<2;j++)
                {
                    int x=j==0?73:268;
                    Key(x,220,28,34,hover==(j==0?Hit.Minus:Hit.Plus)?Hot:Case);
                    Rect(x+7,234,14,3,Screen);
                    if(j!=0) Rect(x+13,228,3,15,Screen);
                }
                Box(102,216,164,41,Ink,3);Box(103,217,162,39,Screen);
                int goal=MeterX+t.Target*MeterWidth/Steps, needle=MeterX+t.Level*MeterWidth/Steps;
                int radius=4+t.Tolerance*MeterWidth/Steps;
                Rect(goal-radius+1,221,2*radius-1,31,C(0x375047));
                for(int j=0;j<=Steps;j++)
                {
                    int x=MeterX+j*MeterWidth/Steps;
                    Rect(x-1,230,3,12,t.InRange(j)?Good:j<=t.Level?c:Wall);
                    Rect(x,244,1,j%4==0?4:2,Shade);
                }
                for(int j=-1;j<=1;j+=2)
                {
                    int x=goal+radius*j, cap=Math.Min(5,radius-1);
                    Rect(x,222,1,29,Good);
                    Rect(j<0?x:x-cap+1,222,cap,1,Good);Rect(j<0?x:x-cap+1,250,cap,1,Good);
                }
                Rect(needle-1,226,3,22,Ink);Rect(needle,226,1,22,Paper);
                for(int j=0;j<5;j++) Rect(needle-4+j,220+j,9-j*2,1,Paper);
            }
            if(game.Ready) Key(310,215,113,43,hover==Hit.Finish?Hot:Good);
            else
            {
                Box(310,214,113,43,Ink,3); Box(311,215,111,41,Deep,2);
                for(int i=0;i<3;i++)
                {
                    int x=333+i*33;
                    Circle(x,235,13,Screen);
                    if(game.Tracks[i].Ready) Tick(x,235,Good);
                    else Icon(i,x,235,game.Selected==i?Channel[i]:Shade,Screen);
                    Rect(x-8,251,17,2,game.Tracks[i].Ready?Good:game.Selected==i?Channel[i]:Wall);
                }
            }
        }
        internal void Draw(RoughCutSession game,int mx,int my)
        {
            var hover=game.At(mx,my);
            Shell(hover,game.Speed);
            for(int i=0;i<3;i++) Lane(game,i,mx,my);
            Controls(game,hover);
        }
    }
}
