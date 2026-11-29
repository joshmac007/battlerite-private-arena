using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

public sealed class PrivateArena : MonoBehaviour
{
    [Serializable] public class Fighter
    {
        public int seat,marks,score;
        public string name,champion;
        public string[] rites;
        public int energy;
        public float guard;
        public float x,z,fx,fz,hp,ex,ez;
        public bool ready,echo,rematch;
    }
    [Serializable] public class ArenaEvent
    {
        public int id,actor,target;
        public string kind,slot,spell,style;
        public float x,z,tx,tz,health,damage,healing,shield,absorbed,duration;
        public bool hit;
    }
    [Serializable] public class AbilityBar { public string slot,name; public float cd; }
    [Serializable] public class Frame
    {
        public int seat,serial,round,teamSize,lobbyId,ping;
        public string phase;
        public float seconds;
        public Fighter[] players;
        public ArenaEvent[] events;
        public AbilityBar[] bar;
        public string feedback;
    }
    [Serializable] public class InputFrame
    {
        public bool ready,rematch;
        public string champion; public string[] rites; public int lobbyId;
        public float mx,mz,ax,az;
        public int after;
        public string cast="";
    }

    private string folder,notice="Waiting for the other player";
    private StreamWriter controls;
    private Frame world;
    private readonly Transform[] models=new Transform[6];
    private readonly Transform[] visuals=new Transform[6];
    private readonly string[] identities=new string[6];
    private readonly float[] struck=new float[6];
    private readonly bool[] down=new bool[6];
    private readonly Vector3[] positions=new Vector3[6];
    private readonly GameObject[] indicators=new GameObject[6];
    private readonly GameObject[] echoes=new GameObject[6];
    private Camera cam;
    private Material glow;
    private int after;
    private float next;
    private Action<string> capture;
    private bool capturedHit;
    private readonly Vector3 centre=new Vector3(-20,0,2);
    private static readonly Color[] Colors={VesperModel.Mint,VesperModel.Amber};
    private static readonly string[] Keys={"1 / LMB","2 / RMB","SPACE","Q","E","R","F","3 · EX","4 · EX"};
    private GUIStyle hud;

    private ArenaSelection selection;
    private Action<string,Transform> buildRetail;
    private int lobbyId;
    private bool rematchVote,capturedLobby;
    public void Begin(string directory,Action<string> screenshot, GameObject selectPrefab,Action<string,Transform> retail)
    {
        folder=directory; capture=screenshot;buildRetail=retail;
        selection=gameObject.AddComponent<ArenaSelection>();
        selection.Begin(Path.Combine(folder,"selection.json"),selectPrefab);
        controls=new StreamWriter(new FileStream(Path.Combine(folder,"controls.ndjson"),FileMode.Append,FileAccess.Write,FileShare.ReadWrite));
        controls.AutoFlush=true;
        foreach(Camera c in Camera.allCameras)c.enabled=false;
        cam=new GameObject("Duel camera").AddComponent<Camera>();
        cam.transform.position=centre+new Vector3(0,13,-9);
        cam.transform.LookAt(centre); cam.orthographic=true; cam.orthographicSize=6.7f; cam.depth=100;
        var light=new GameObject("Arena sun").AddComponent<Light>();
        light.type=LightType.Directional; light.intensity=.8f;
        light.transform.rotation=Quaternion.Euler(55,-20,0);
        RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.7f,.7f,.75f);
        glow=new Material(Shader.Find("Sprites/Default"));
        Debug.Log("Private arena loaded "+UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
    }

    private GameObject Ring(Vector3 pos,float radius,Color tint,float width)
    {
        var obj=new GameObject("Arena signal");
        var line=obj.AddComponent<LineRenderer>();
        line.sharedMaterial=glow; line.useWorldSpace=false; line.SetVertexCount(33);
        line.SetColors(tint,tint); line.SetWidth(width,width);
        for(int i=0;i<=32;i++)
        {
            float a=i*Mathf.PI/16;
            line.SetPosition(i,new Vector3(radius*Mathf.Cos(a),0,radius*Mathf.Sin(a)));
        }
        obj.transform.position=pos;
        return obj;
    }

    private void ReadFrame()
    {
        if(File.Exists(Path.Combine(folder,"error.txt")))
        {
            notice="Lost connection to host. Esc to exit.";
            return;
        }
        string path=Path.Combine(folder,"state.json");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(stream))
            world=JsonUtility.FromJson<Frame>(reader.ReadToEnd());
        bool[] present=new bool[6];
        foreach(Fighter p in world.players)
        {
            int i=p.seat;
            present[i]=true;
            positions[i]=centre+new Vector3(p.x,0,p.z);
            string identity=p.champion+" / "+p.name;
            if(models[i]==null || identities[i]!=identity)
            {
                if(models[i]!=null){Destroy(models[i].gameObject);Destroy(indicators[i]);Destroy(echoes[i]);}
                var model=new GameObject(identity);
                identities[i]=identity;
                models[i]=model.transform;
                models[i].position=positions[i];
                visuals[i]=new GameObject("Animated rig").transform;
                visuals[i].SetParent(models[i],false);
                if(p.champion=="nacre")visuals[i].gameObject.AddComponent<NacreModel>();
                else if(p.champion=="vesper")visuals[i].gameObject.AddComponent<VesperModel>();
                else buildRetail(p.champion,visuals[i]);
                Debug.Log("Private arena fighter "+p.seat+" "+p.champion+" rites="+string.Join(",",p.rites));
                indicators[i]=Ring(positions[i],.68f,Colors[i%2],.06f);
            }
            down[i]=p.hp<=0;
            if(Mathf.Abs(p.fx)+Mathf.Abs(p.fz)>.01f)
                models[i].rotation=Quaternion.LookRotation(new Vector3(p.fx,0,p.fz));
            if(p.echo && echoes[i]==null) echoes[i]=Ring(Vector3.zero,.82f,Colors[i%2],.12f);
            if(p.echo)echoes[i].transform.position=centre+new Vector3(p.ex,.28f,p.ez);
            else if(echoes[i]!=null) Destroy(echoes[i]);
        }
        for(int i=0;i<models.Length;i++) if(!present[i] && models[i]!=null)
        {
            Destroy(models[i].gameObject);Destroy(indicators[i]);Destroy(echoes[i]);
        }
        foreach(var e in world.events) if(e.id>after)
        {
            after=e.id;
            Debug.Log("Private arena event "+e.id+" "+e.kind+" "+e.spell+" actor="+e.actor+" targetHP="+e.health+" localSeat="+world.seat);
            if(e.kind=="windup")StartCoroutine(Telegraph(e));
            if(e.kind=="fight") notice="Fight";
            if(e.kind=="leave") notice="Player disconnected";
            if(e.kind=="round_win" || e.kind=="match_win")
                notice=(e.actor%2==world.seat%2 ? "Your team won the " : "Enemy team won the ")+(e.kind=="round_win" ? "round" : "match");
            if(e.kind=="cast" && models[e.actor]!=null && models[e.target]!=null)
            {
                visuals[e.actor].gameObject.SendMessage("Cast",e.style);
                if(e.hit)struck[e.target]=Time.time+.25f;
                StartCoroutine(Pulse(e));
                notice=e.spell+(e.damage>0 ? "   −"+e.damage+" HP" : "")+(e.healing>0 ? "   +"+e.healing+" HP" : "")+(e.absorbed>0 ? "   "+e.absorbed+" blocked" : "");
                if(!capturedHit && e.damage>0) { capturedHit=true; capture("first-hit"); }
            }
        }
        after=Math.Max(after,world.serial);
    }

    private IEnumerator Telegraph(ArenaEvent e)
    {
        Vector3 a=centre+new Vector3(e.x,.18f,e.z),b=centre+new Vector3(e.tx,.18f,e.tz);
        var tint=Colors[e.actor%2];
        var obj=Ring(e.style=="finish"?b:a,e.style=="wave"?Vector3.Distance(a,b):e.style=="finish"?1.15f:.62f,tint,.055f);
        if(e.style=="bolt"){
            var ray=new GameObject("Aim warning").AddComponent<LineRenderer>();
            ray.transform.SetParent(obj.transform,false);ray.sharedMaterial=glow;
            ray.SetColors(tint,tint);ray.SetWidth(.10f,.03f);ray.SetVertexCount(2);
            ray.SetPosition(0,a);ray.SetPosition(1,b);
        }
        yield return new WaitForSeconds(e.duration);
        Destroy(obj);
    }

    private IEnumerator Pulse(ArenaEvent e)
    {
        Vector3 start=centre+new Vector3(e.x,1,e.z), end=centre+new Vector3(e.tx,1,e.tz);
        bool self=e.style=="ward" || e.style=="mend" || e.style=="cleanse";
        Color tint=self ? new Color(.35f,1,.63f) : e.style=="finish" ? new Color(1,.85f,.57f) : Colors[e.actor%2];
        if(e.style=="finish") start=end+Vector3.up*3;
        var obj=Ring(end,.8f,tint,.11f);
        var beam=new GameObject("Cast trail").AddComponent<LineRenderer>();
        beam.sharedMaterial=glow; beam.SetColors(tint,tint); beam.SetWidth(.12f,.07f); beam.SetVertexCount(2);
        beam.SetPosition(0,start); beam.SetPosition(1,end);
        for(float t=0;t<.42f;t+=Time.unscaledDeltaTime)
        {
            obj.transform.localScale=Vector3.one*(.15f+t*(e.style=="finish" || e.style=="wave" ? 8 : 3));
            if(self)obj.transform.position=end+Vector3.up*(t-.4f);
            if(e.style=="bolt")beam.SetPosition(0,Vector3.Lerp(start,end,t/.42f));
            yield return null;
        }
        Destroy(obj); Destroy(beam.gameObject);
    }

    private void Update()
    {
        if(controls==null)return;
        if(Input.GetKeyDown(KeyCode.Escape)){Application.Quit();return;}
        if(world!=null){
            if(lobbyId!=world.lobbyId){lobbyId=world.lobbyId;selection.confirmed=false;rematchVote=false;}
            bool picking=world.phase=="lobby" && !selection.confirmed;
            selection.Show(picking,"Team "+(world.seat%2==0?"Mint":"Gold")+"    /    "+world.teamSize+"v"+world.teamSize+
                "\n"+world.players.Length+" / "+(world.teamSize*2)+" players connected");
            if(picking && !capturedLobby){capturedLobby=true;capture("selection");}
            if(world.phase=="finished" && Input.GetKeyDown(KeyCode.Return))rematchVote=true;
        }
        string cast="";
        if(Input.GetKeyDown(KeyCode.Alpha1)||Input.GetMouseButtonDown(0))cast="primary";
        else if(Input.GetKeyDown(KeyCode.Alpha2)||Input.GetMouseButtonDown(1))cast="secondary";
        else if(Input.GetKeyDown(KeyCode.Space))cast="travel";
        else if(Input.GetKeyDown(KeyCode.Q))cast="q";
        else if(Input.GetKeyDown(KeyCode.E))cast="e";
        else if(Input.GetKeyDown(KeyCode.R))cast="r";
        else if(Input.GetKeyDown(KeyCode.F))cast="f";
        else if(Input.GetKeyDown(KeyCode.Alpha3))cast="ex2";
        else if(Input.GetKeyDown(KeyCode.Alpha4))cast="exe";
        if(Time.unscaledTime>=next || cast.Length>0)
        {
            next=Time.unscaledTime+.04f;
            ReadFrame();
            var move=new Vector3((Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0),0,
                (Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0)).normalized;
            Vector3 aim=Vector3.zero;
            if(cast=="travel" && move.sqrMagnitude>0)aim=move;
            else if((Input.GetMouseButtonDown(0)||Input.GetMouseButtonDown(1)) && models[world.seat]!=null)
            {
                Ray ray=cam.ScreenPointToRay(Input.mousePosition);float distance;
                if(new Plane(Vector3.up,Vector3.zero).Raycast(ray,out distance))
                    aim=(ray.GetPoint(distance)-positions[world.seat]).normalized;
            }
            if(world.phase!="fight")cast="";
            controls.WriteLine(JsonUtility.ToJson(new InputFrame{ready=selection.confirmed,champion=selection.Current.id,
                rites=selection.Rites,rematch=rematchVote,lobbyId=lobbyId,mx=move.x,mz=move.z,ax=aim.x,az=aim.z,after=after,cast=cast}));
        }
        for(int i=0;i<models.Length;i++) if(models[i]!=null)
        {
            float speed=Mathf.Min(6,(positions[i]-models[i].position).magnitude*24);
            visuals[i].gameObject.SendMessage("Locomotion",speed);
            float recoil=Mathf.Clamp01((struck[i]-Time.time)/.25f);
            Quaternion pose=Quaternion.Euler(-17*recoil,0,down[i]?78:0);
            visuals[i].localRotation=Quaternion.Slerp(visuals[i].localRotation,pose,1-Mathf.Exp(-14*Time.unscaledDeltaTime));
            models[i].position=Vector3.Lerp(models[i].position,positions[i],1-Mathf.Exp(-24*Time.unscaledDeltaTime));
            indicators[i].transform.position=models[i].position+Vector3.up*.15f;
        }
    }
    private void OnGUI()
    {
        if(world==null || (world.phase=="lobby"&&!selection.confirmed))return;
        GUI.depth=-150;
        int mint=0,gold=0;
        foreach(Fighter f in world.players)if(f.seat%2==0)mint=f.score;else gold=f.score;
        GUI.Box(new Rect(16,16,220,45),world.teamSize+"v"+world.teamSize+"   ·   Mint "+mint+" : "+gold+" Gold\n"+(world.round==0 ? "Waiting for players" : "Round "+world.round)+"   ·   "+world.ping+" ms");
        if(hud==null){hud=new GUIStyle(GUI.skin.box);hud.fontSize=12;hud.alignment=TextAnchor.MiddleCenter;hud.wordWrap=true;}
        Fighter local=null;
        Rect[] plates=new Rect[world.players.Length];
        int count=0;
        foreach(Fighter p in world.players)
        {
            Vector3 v=cam.WorldToScreenPoint(models[p.seat].position+Vector3.up*2.5f);
            GUI.color=Colors[p.seat%2];
            if(p.seat==world.seat)local=p;
            string who=p.seat==world.seat?"You":p.name;
            string label=string.Equals(who,p.champion,StringComparison.OrdinalIgnoreCase)?who:who+" / "+p.champion.Replace('_',' ');
            Rect plate=new Rect(Mathf.Clamp(v.x-60,2,Screen.width-122),Screen.height-v.y-26,120,38);
            for(int attempt=0;attempt<count;attempt++){
                bool overlap=false;
                for(int j=0;j<count;j++)if(plate.Overlaps(plates[j])){plate.y=plates[j].y-39;overlap=true;break;}
                if(!overlap)break;
            }
            plates[count++]=plate;
            GUI.Box(plate,label+"\n"+(p.hp<=0?"KO":p.hp+" HP"+(p.guard>0?" +"+p.guard:"")+"   ·   "+p.marks+"/3"),hud);
            GUI.DrawTexture(new Rect(plate.x+2,plate.yMax-3,(plate.width-4)*p.hp/100f,2),Texture2D.whiteTexture);
        }
        GUI.color=Color.white;
        if(local!=null) GUI.Box(new Rect(Screen.width-275,16,259,45),
            (local.seat%2==0?"Mint team":"Gold team")+"   ·   Energy "+local.energy+"/100\n"+
            string.Join("  /  ",local.rites).Replace('_',' '),hud);
        GUI.Box(new Rect((Screen.width-480)/2,Screen.height-100,480,30),
            world.phase=="countdown" ? "Round begins in "+Mathf.CeilToInt(world.seconds) :
            world.phase=="finished"?notice+(rematchVote?"   /   Rematch requested":"   /   Enter for rematch") :
            world.phase=="lobby"?"Locked in. Waiting for all players." : !string.IsNullOrEmpty(world.feedback)?world.feedback:notice,hud);
        float width=(Screen.width-24f)/9;
        for(int i=0;i<world.bar.Length;i++)
        {
            AbilityBar a=world.bar[i];GUI.color=a.cd>.05f ? Color.gray : Color.white;
            GUI.Box(new Rect(12+i*width,Screen.height-65,width-2,53),Keys[i]+"\n"+a.name+
                (a.cd>.05f?"\n"+a.cd.ToString("0.0")+"s":""),hud);
        }
        GUI.color=Color.white;
    }
    private void OnDestroy(){if(controls!=null)controls.Dispose();}
}
