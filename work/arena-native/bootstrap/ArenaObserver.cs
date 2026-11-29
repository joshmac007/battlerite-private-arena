using System;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using Gameplay;
using Gameplay.GameObjects;
public static partial class TrainingWireProfile {
    static int arenaTick=-1, arenaControlled, arenaStart=-1;
    static bool picture;
    static int[] heroes={20,26,32,38,200,202};
    static GameObjectId Id(int i){return new GameObjectId((uint)i,1);}
    static string QueryArena(GameClient world,int id,string name) {
        object[] args={Id(id),name,null};
        return (bool)read.Invoke(world,args)?args[2].ToString():"?";
    }
    static void ObserveArena(GameClient world) {
        if(read==null) return;
        int tick=(int)nativeTick.GetValue(world);
        if(tick<=arenaTick || tick<294) return;
        arenaTick=tick;
        arenaControlled=(int)((GameObjectId)Call(world,"#8Tb")).Index;
        string anchor=Path.Combine(Directory.GetParent(Path.GetDirectoryName(ResultFile("native.csv"))).FullName,"go.txt");
        if(arenaStart<0 && File.Exists(anchor)) int.TryParse(File.ReadAllText(anchor),out arenaStart);
        if(tick%3!=0 && tick!=299) return;
        var lines=new List<string>();
        foreach(int i in heroes) {
            int type;
            if(!TryType(world,Id(i),out type)) continue;
            object[] q={Id(i),"Position",null};
            if(!(bool)read.Invoke(world,q)) continue;
            MathCore.Vector2 pos=(GameValue)q[2];
            lines.Add(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5:R},{6:R},{7}",tick,arenaControlled,i,type,QueryArena(world,i,"Team"),pos.X,pos.Y,QueryArena(world,i,"Health")));
        }
        if(lines.Count>0)File.AppendAllText(ResultFile("native.csv"),string.Join(Environment.NewLine,lines.ToArray())+Environment.NewLine);
        if(tick%30==0 || tick==297) {
            var names=new[]{"CurrentPhase","CurrentRound","RoundsToWin","TeamSize","Team1Score","Team2Score","IsMatchStarted","KeepEverythingAtSpawn"};
            var s=new List<string>();
            foreach(string name in names)s.Add(name+"="+QueryArena(world,5,name));
            object[] phase={Id(5),"CurrentPhase",null};
            if((bool)read.Invoke(world,phase)){GameObjectId entity=(GameValue)phase[2];int type;if(TryType(world,entity,out type))s.Add("phaseType="+type);}
            
            var hud=Call(world,"#3Sb");object[] request={"TopbarHud",null,true};
            if(hud!=null && (bool)hud.GetType().GetMethod("#Udc",Any).Invoke(hud,request)){
                var data=((Gameplay.View.HudState)request[1]).Data;
                bool started=data.Get("IsRoundStarted");float seconds=data.Get("TimeUntilSudden");
                int left=data.Get("Team1Score"),right=data.Get("Team2Score");
                s.Add("HUDStarted="+started+" HUDTimer="+seconds+" HUDScore="+left+"-"+right);
            }
            if(!picture && arenaStart>0 && tick>=arenaStart+55 && Array.IndexOf(Environment.GetCommandLineArgs(),"-arenaCapture")>=0){picture=true;UnityEngine.Application.CaptureScreenshot(ResultFile("native-arena.png"));}
            File.AppendAllText(ResultFile("rounds.txt"),tick+" "+string.Join(" ",s.ToArray())+Environment.NewLine);
        }
        if(tick>=300 && !File.Exists(ResultFile("arena-schema.txt"))) {
            Schema(world,Id(5),"arena-schema.txt"); Schema(world,Id(0),"blc-schema.txt");
            foreach(int i in heroes){int type;if(TryType(world,Id(i),out type))Schema(world,Id(i),"hero-"+i+"-schema.txt");}
        }
    }
    static void ArenaInput(ref ClientInputData input) {
        int seat=Array.IndexOf(heroes,arenaControlled);
        if(arenaStart<0 || seat<0) return;
        int age=arenaTick-arenaStart-36*seat;
        var direction=age>=0 && age<18 ? new MathCore.Vector2(0,seat%2==0?1f:-1f) : new MathCore.Vector2();
        input.InputDirection=direction;input.LocalSpaceInputDirection=direction;
        input.InputFlags=direction.Y!=0f?InputFlags.Move:InputFlags.None;
    }
}

