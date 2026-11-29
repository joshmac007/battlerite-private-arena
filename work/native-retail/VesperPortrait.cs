using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using BloodGUI;
using UnityEngine;

public static class VesperPortrait
{
    const int Champion=1937802501;
    static readonly Dictionary<string,Sprite> cache=new Dictionary<string,Sprite>();
    static readonly HashSet<string> recorded=new HashSet<string>();
    sealed class PlayerRow {
        public Component Image;
        public StunNetwork.UserId User;
        public bool Local,Dead;
        public PlayerHUDStyleData Style;
        public Data_PlayerInfo Native;
        public bool Upgrades,ItemTooltip,Royale;
        public int LastHealth=-1,LastMaxHealth,LastEnergy=-1,LastMaxEnergy;
    }
    static readonly Dictionary<Component,PlayerRow> rows=new Dictionary<Component,PlayerRow>();
    static FieldInfo imageField;
    static MethodInfo updateRow;
    static FieldInfo healthValue,energyImage,energyFraction;
    static bool replayingRow;
    static PropertyInfo spriteProperty;
    static float nextRefresh,probeAt;
    static readonly Dictionary<int,string> abilityIcons=new Dictionary<int,string>{
        {1937802502,"chime"},{1937802504,"echo-step"},{1937802506,"backbeat"},
        {1937802509,"undertone"},{1937802510,"tollgate"},{1937802511,"hush"},
        {1937802512,"canticle"},{1937802513,"death-knell"},{1937802514,"discord"},
        {1937802515,"sanctuary"}
    };
    static Sprite Load(string path) {
        Sprite sprite;
        if(cache.TryGetValue(path,out sprite)) return sprite;
        Texture2D texture=null;
        try {
            var full=Path.Combine(Path.Combine(Path.GetDirectoryName(Application.dataPath),"VesperArt"),path);
            if(!File.Exists(full)) return null;
            texture=new Texture2D(2,2,TextureFormat.ARGB32,false);
            if(!texture.LoadImage(File.ReadAllBytes(full))) return null;
            texture.wrapMode=TextureWrapMode.Clamp;texture.filterMode=FilterMode.Bilinear;
            sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100f);
            if(sprite!=null) {
                sprite.name=(path.StartsWith("illaoi",StringComparison.OrdinalIgnoreCase)?"Illaoi ":"Vesper ")+Path.GetFileNameWithoutExtension(path);
                sprite.hideFlags=HideFlags.DontUnloadUnusedAsset;
                texture.hideFlags=HideFlags.DontUnloadUnusedAsset;
                cache.Add(path,sprite);texture=null;
            }
            return sprite;
        } catch(IOException) {return null;}
        catch(UnauthorizedAccessException) {return null;}
        catch(UnityException) {return null;}
        finally {if(texture!=null) UnityEngine.Object.Destroy(texture);}
    }
    static void LogOnce(string key,string message) {
        if(!recorded.Add(key)) return;
        var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-wireResultDir");
        if(i>=0 && i+1<args.Length) File.AppendAllText(Path.Combine(args[i+1],"portrait-runtime.txt"),message+Environment.NewLine);
    }
    public static Sprite Catalog(GameObjectTypeId id) {
        return ChampionPortrait(id.Id);
    }
    static Sprite ChampionPortrait(int id) {
        if(id==VesperPresentation.IllaoiType) return Load(Path.Combine("illaoi","portrait.png"));
        return id==Champion?Load("portrait.png"):null;
    }
    public static Sprite Ability(Sprite original,GameObjectTypeId id) {
        string slug;
        int index=id.Id-1937802519;
        if(index>=0 && index<VesperPresentation.IllaoiIcons.Length) {
            var custom=Load(Path.Combine("illaoi",VesperPresentation.IllaoiIcons[index]+".png"));
            return custom==null?original:custom;
        }
        if(!abilityIcons.TryGetValue(id.Id,out slug)) return original;
        var sprite=Load(Path.Combine("icons",slug+".png"));
        return sprite==null?original:sprite;
    }
    public static Sprite Hud(Sprite original,GameObjectId id,GameObjectTypeId type,bool local) {
        if(!VesperPresentation.IsVesperHudRow(id,local)) return original;
        var sprite=ChampionPortrait(VesperPresentation.HudChampionType(id,local));
        if(sprite==null) return original;
        LogOnce("hud"+id.Index+local,"live HUD portrait row="+id+" rowType="+type.Id+" local="+local+" sprite="+sprite.name);
        return sprite;
    }
    // The recorded Training world can populate this native UI row before the
    // custom champion receives control. Retain the binding's user, never its slot.
    public static void ObservePlayerRow(Component row,PlayerHUDStyleData style,ref Data_PlayerInfo data,bool upgrades,bool itemTooltip,bool royale) {
        if(replayingRow) return;
        if(!rows.ContainsKey(row)) {
            if(imageField==null) imageField=row.GetType().GetField("_CharacterIcon",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            var image=imageField==null?null:imageField.GetValue(row) as Component;
            if(image==null) return;
            if(spriteProperty==null) spriteProperty=image.GetType().GetProperty("sprite");
            if(spriteProperty==null) return;
            if(updateRow==null) {
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                updateRow=row.GetType().GetMethod("UpdateData",flags);
                healthValue=row.GetType().GetField("_HealthTextValue",flags);
                energyImage=row.GetType().GetField("_EnergyBar",flags);
                energyFraction=energyImage.FieldType.GetField("_Value",flags);
            }
            rows.Add(row,new PlayerRow{Image=image});
        }
        var state=rows[row];
        state.Local=data.LocalPlayer;state.User=data.UserId;state.Dead=data.IsDead;
        state.Style=style;state.Native=data;state.Upgrades=upgrades;state.ItemTooltip=itemTooltip;state.Royale=royale;
        if(!state.Dead && VesperPresentation.IsVesperPlayerRow(state.User,state.Local)) {
            var own=ChampionPortrait(VesperPresentation.HudChampionType(default(GameObjectId),true));
            if(own!=null) data.CharacterIcon=own;
            ApplyVitals(ref data);
        }
    }
    static void ApplyVitals(ref Data_PlayerInfo data) {
        int maxHp=VesperPresentation.LocalMaxHealth,maxEnergy=VesperPresentation.LocalMaxEnergy;
        if(maxHp<=0 || maxEnergy<=0) return;
        int hp=VesperPresentation.LocalHealth,energy=VesperPresentation.HudEnergy;
        data.Health=new CurrentMaxVaue{Current=hp,Max=maxHp};
        data.Energy=new CurrentMaxVaue{Current=energy,Max=maxEnergy};
        var crit=data.CriticalHealth.GetValueOrDefault();
        var recovery=data.RecoveryHealth.GetValueOrDefault();
        data.CriticalHealth=new CurrentMaxVaue{Current=Mathf.Clamp(crit.Current,0,hp),Max=maxHp};
        data.RecoveryHealth=new CurrentMaxVaue{Current=Mathf.Clamp(recovery.Current,0,maxHp-hp),Max=maxHp};
    }
    internal static void RefreshPlayerRows() {
        if(Time.unscaledTime<nextRefresh) return;
        nextRefresh=Time.unscaledTime+.15f;
        if(probeAt==0) probeAt=Time.unscaledTime+3f;
        if(Time.unscaledTime>=probeAt && !recorded.Contains("corner") &&
            Array.IndexOf(Environment.GetCommandLineArgs(),"-profileTrainingWire")>=0) InspectCorner();
        foreach(var item in rows) {
            var state=item.Value;
            if(item.Key==null || state.Image==null || !item.Key.gameObject.activeInHierarchy || state.Dead ||
                !VesperPresentation.IsVesperPlayerRow(state.User,state.Local)) continue;
            var own=ChampionPortrait(VesperPresentation.HudChampionType(default(GameObjectId),true));
            int hp=VesperPresentation.LocalHealth,energy=VesperPresentation.HudEnergy;
            int maxHp=VesperPresentation.LocalMaxHealth,maxEnergy=VesperPresentation.LocalMaxEnergy;
            if(maxHp>0 && maxEnergy>0 && (state.LastHealth!=hp || state.LastEnergy!=energy ||
                state.LastMaxHealth!=maxHp || state.LastMaxEnergy!=maxEnergy)) {
                var data=state.Native;ApplyVitals(ref data);
                if(own!=null) data.CharacterIcon=own;
                replayingRow=true;
                try {updateRow.Invoke(item.Key,new object[]{state.Style,data,state.Upgrades,state.ItemTooltip,state.Royale});}
                finally {replayingRow=false;}
                state.LastHealth=hp;state.LastMaxHealth=maxHp;state.LastEnergy=energy;state.LastMaxEnergy=maxEnergy;
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-profileTrainingWire")>=0) {
                    var meter=energyImage.GetValue(item.Key);
                    LogOnce("rowVitals"+hp+"/"+energy,"native player row current="+hp+"/"+maxHp+" energy="+energy+
                        "/"+maxEnergy+" renderedHP="+healthValue.GetValue(item.Key)+" renderedEnergyFraction="+
                        (meter==null?"hidden":energyFraction.GetValue(meter).ToString())+" showEnergy="+state.Style.ShowEnergy);
                }
            }
            if(own==null) continue;
            var image=(Sprite)spriteProperty.GetValue(state.Image,null);
            if(image!=own) spriteProperty.SetValue(state.Image,own,null);
            var readBack=(Sprite)spriteProperty.GetValue(state.Image,null);
            LogOnce("cachedRow"+state.User,"live HUD player row="+item.Key.name+" user="+state.User+
                " local="+state.Local+" sprite="+(readBack==null?"missing":readBack.name));
        }
    }
    static void InspectCorner() {
        var imageType=Type.GetType("UnityEngine.UI.Image, UnityEngine.UI");
        if(imageType==null) {LogOnce("corner","corner inspection unavailable");return;}
        var info=imageType.GetProperty("sprite");
        var list=new List<string>();
        foreach(Component image in UnityEngine.Object.FindObjectsOfType(imageType)) {
            var rect=image.transform as RectTransform;
            var canvas=image.GetComponentInParent<Canvas>();
            if(rect==null || canvas==null) continue;
            var c=RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,rect.TransformPoint(rect.rect.center));
            if(c.x<0 || c.x>Screen.width*.053f || c.y<Screen.height*.89f || c.y>Screen.height) continue;
            var sprite=(Sprite)info.GetValue(image,null);
            if(sprite==null) continue;
            var path=image.name;
            for(var p=image.transform.parent;p!=null && path.Length<220;p=p.parent) path=p.name+"/"+path;
            list.Add(path+" = "+sprite.name);
        }
        LogOnce("corner","visible top-left UI ("+rows.Count+" cached player rows) "+string.Join(" | ",list.ToArray()));
    }
    internal static void VerifyCatalog() {
        if(recorded.Contains("test")) return;
        if(Catalog(new GameObjectTypeId(Champion))==null) {
            LogOnce("test","portrait.png unavailable; native sprite fallback active");
            return;
        }
        // Exercise the patched retail helper on its Vesper short-circuit, without loading a menu.
        var binding=typeof(GameClient).Assembly.GetType("StunGUI.BindingHelper");
        var helper=binding.GetMethod("GetChampionIcon",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static);
        Sprite sprite;
        try {sprite=(Sprite)helper.Invoke(null,new object[]{null,null,new GameObjectTypeId(Champion),true});}
        catch(TargetInvocationException ex) {LogOnce("test","native Collection lookup failed: "+ex.GetBaseException().Message);return;}
        bool scoped=Catalog(new GameObjectTypeId(1))==null;
        LogOnce("test","native Collection lookup id="+Champion+" sprite="+(sprite==null?"missing":sprite.name)+
            " pixels="+(sprite==null?0:sprite.texture.width)+" otherTypeUsesNative="+scoped);
    }
}
