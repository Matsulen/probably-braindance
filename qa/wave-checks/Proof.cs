using System.Text.Json;
using BraindanceExpansion;
using static BraindanceExpansion.RoughCutSession;

// Optional QA export for visual inspection outside Unity. Each tile comes from RoughCutScreen.Draw.
static class Proof
{
    public static void Export(string file, int grade)
    {
        var screen=new RoughCutScreen();
        var id=new Guid("5410cb23-6aea-4172-8e1a-a5aae0dfb23f");
        var tiles=new Dictionary<string,string>();
        var spans=new Dictionary<string,int[]>();
        void Tile(string key,int top,int h)
        {
            var rgba=new byte[Width*h*4];
            int j=0;
            for(int y=top;y<top+h;y++)
                for(int x=0;x<Width;x++)
                {
                    var p=screen.Pixels[(Height-1-y)*Width+x];
                    rgba[j++]=p.r; rgba[j++]=p.g; rgba[j++]=p.b; rgba[j++]=p.a;
                }
            tiles[key]=Convert.ToBase64String(rgba);
        }
        RoughCutSession Start(int index,int mask)
        {
            var game=new RoughCutSession(id,grade);
            game.Click(30,FirstRow+RowStep*index+10);
            for(int j=0;j<game.Current.GapCount;j++)
                if((mask & (1<<j))!=0) game.Current.Cut(Enumerable.Range(0,Samples).First(x=>game.Current.Gap(x)==j));
            return game;
        }
        var first=Start(0,0);
        int count=first.Current.GapCount, full=(1<<count)-1;
        screen.Draw(first,-1,-1); Tile("base",0,Height);
        screen.Draw(first,410,15); Tile("close",0,FirstRow);
        for(int i=0;i<3;i++)
        {
            int top=FirstRow+i*RowStep;
            for(int k=0;k<=full;k++)
            {
                var g=Start(i,k);
                var track=g.Current;
                string name=i+"-"+k;
                spans[name]=Enumerable.Range(0,Samples).Select(track.Gap).ToArray();
                for(int level=0;level<=(k==full?Steps:0);level++)
                {
                    string frame=name+"-"+level;
                    track.Tune(level);
                    screen.Draw(g,-1,-1);
                    Tile(frame+"-on",top,RowHeight);
                    Tile(frame+"-meter",206,58);
                    if(k<full)
                    {
                        for(int s=0;s<count;s++)
                        {
                            int x=Array.IndexOf(spans[name],s);
                            if(x<0)continue;
                            screen.Draw(g,WaveX+x,top+10);
                            Tile(frame+"-over"+s,top,RowHeight);
                        }
                    }
                    g.Click(30,FirstRow+((i+1)%3)*RowStep+10);
                    screen.Draw(g,-1,-1); Tile(frame+"-off",top,RowHeight);
                    g.Click(30,top+10);
                }
            }
        }
        for(int mask=0;mask<8;mask++)
        {
            for(int active=0;active<3;active++)
            {
                var g=new RoughCutSession(id,grade);
                for(int j=0;j<3;j++)
                {
                    if((mask & (1<<j))==0)continue;
                    var t=g.Tracks[j];
                    for(int s=0;s<count;s++)t.Cut(Enumerable.Range(0,Samples).First(x=>t.Gap(x)==s));
                    t.Tune(t.Target);
                }
                g.Click(30,FirstRow+active*RowStep+10);
                screen.Draw(g,-1,-1);
                Tile($"status{active}-{mask}",206,58);
            }
        }
        File.WriteAllText(file,JsonSerializer.Serialize(new {tiles,spans,full,count,tracks=first.Tracks.Select(t=>new {t.Level,t.Target,t.Tolerance})}));
    }
}
