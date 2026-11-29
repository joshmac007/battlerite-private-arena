using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

public sealed class VesperController : MonoBehaviour
{
    private Transform hero,target;
    private Camera arena;
    private Func<string,string[]> request;
    private Action<string> capture;
    private Vector3 position,echoPos,camOffset;
    private float hp,maxHp,range,echoTime,chimeCd,stepCd,markTime,nextTick;
    private int marks;
    private string message="Chime a target three times to prime Death Knell.";
    private GameObject echoRing;
    private Material glow;
    private AudioSource audioSource;
    private AudioClip[] notes;
    private bool active;
    private static readonly CultureInfo Format=CultureInfo.InvariantCulture;
    private static readonly Color Mint=VesperModel.Mint, Gold=VesperModel.Amber, Violet=new Color(.84f,.58f,1);

    public void Begin(GameObject model,GameObject dummy,Camera camera,Func<string,string[]> send,
                      float health,float max,float chimeRange,Action<string> screenshot)
    {
        hero=model.transform; target=dummy.transform; arena=camera; request=send; capture=screenshot;
        hp=health; maxHp=max; range=chimeRange; position=hero.position;
        camOffset=arena.transform.position-(position+target.position)*.5f;
        glow=new Material(Shader.Find("Sprites/Default"));
        audioSource=gameObject.AddComponent<AudioSource>();
        if(FindObjectOfType<AudioListener>()==null) arena.gameObject.AddComponent<AudioListener>();
        notes=new[]{Bell(392),Bell(494),Bell(587),Bell(784)};
        active=true;
        Debug.Log("Vesper entered TrialsofMountAras at "+position);
    }

    private static AudioClip Bell(float hz)
    {
        const int rate=22050;
        float[] samples=new float[rate];
        for(int i=0;i<samples.Length;i++)
        {
            float t=i/(float)rate, a=2*Mathf.PI*hz*t;
            samples[i]=Mathf.Min(1,t*125)*(.35f*Mathf.Sin(a)*Mathf.Exp(-5*t)+
                .1f*Mathf.Sin(a*2.71f)*Mathf.Exp(-9*t)+.07f*Mathf.Sin(a*4.13f)*Mathf.Exp(-12*t));
        }
        AudioClip clip=AudioClip.Create("Bell "+hz,rate,1,rate,false);
        clip.SetData(samples,0);
        return clip;
    }

    private Vector3 Aim()
    {
        Ray ray=arena.ScreenPointToRay(Input.mousePosition);
        float distance;
        return new Plane(Vector3.up,Vector3.zero).Raycast(ray,out distance) ?
            ray.GetPoint(distance)-hero.position : target.position-hero.position;
    }

    private void Update()
    {
        if(!active) return;
        if(Input.GetKeyDown(KeyCode.Escape)) { Application.Quit(); return; }
        Vector3 move=new Vector3((Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0),0,
            (Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0));
        string action=null;
        Vector3 aim=target.position-position;
        if(Input.GetKeyDown(KeyCode.R)) action="RESET";
        else if(Input.GetKeyDown(KeyCode.Q)) action="RECALL";
        else if(Input.GetKeyDown(KeyCode.F) || Input.GetMouseButtonDown(1)) action="KNELL";
        else if(Input.GetKeyDown(KeyCode.Space)) { action="STEP"; if(move.sqrMagnitude>0) aim=move; }
        else if(Input.GetKeyDown(KeyCode.Alpha1) || Input.GetMouseButtonDown(0))
        { action="CHIME"; if(Input.GetMouseButtonDown(0)) aim=Aim(); }
        else if(Time.unscaledTime>=nextTick)
        {
            action=move.sqrMagnitude>0 ? "MOVE" : "POLL";
            aim=move;
        }
        if(action!=null)
        {
            nextTick=Time.unscaledTime+.035f;
            if(aim.sqrMagnitude<.00001f) aim=hero.forward;
            aim.Normalize();
            Send(action,aim);
        }
        hero.position=Vector3.Lerp(hero.position,position,1-Mathf.Exp(-24*Time.unscaledDeltaTime));
        Vector3 focus=Vector3.Lerp(position,target.position,.43f);
        arena.transform.position=Vector3.Lerp(arena.transform.position,focus+camOffset,1-Mathf.Exp(-4*Time.unscaledDeltaTime));
        if(echoTime<=0 && echoRing!=null) Destroy(echoRing);
    }

    private void Send(string action,Vector3 aim)
    {
        Vector3 before=position;
        string[] s=request(string.Format(Format,"{0} {1:R} {2:R}",action,aim.x,aim.z));
        if(s.Length!=11) throw new InvalidOperationException("Incomplete Vesper state");
        float oldHp=hp;
        position=new Vector3(float.Parse(s[1],Format),0,float.Parse(s[2],Format));
        hp=float.Parse(s[3],Format); marks=int.Parse(s[4]); echoTime=float.Parse(s[5],Format);
        echoPos=new Vector3(float.Parse(s[6],Format),0,float.Parse(s[7],Format));
        chimeCd=float.Parse(s[8],Format); stepCd=float.Parse(s[9],Format); markTime=float.Parse(s[10],Format);
        string result=s[0];
        if(action=="MOVE" || action=="CHIME" || action=="STEP") hero.rotation=Quaternion.LookRotation(aim);
        if(result=="MOVE" || result=="STATE") return;
        float damage=oldHp-hp;
        Debug.Log("Vesper "+action+" => "+result+" health="+hp+" resonance="+marks+" position="+position);
        switch(result)
        {
            case "CHIME": case "MISS":
                Vector3 end=result=="CHIME" ? target.position : before+aim*range;
                StartCoroutine(Beam(before+Vector3.up*1.25f,end+Vector3.up*1.1f,Mint,.25f));
                StartCoroutine(Wave(end,Mint,1.0f,.40f));
                audioSource.PlayOneShot(notes[Math.Max(0,marks-1)]);
                message=result=="MISS" ? "Chime missed" : "Chime   −"+damage+" HP";
                break;
            case "STEP":
                StartCoroutine(Beam(before+Vector3.up*.6f,position+Vector3.up*.6f,Violet,.5f));
                if(echoRing!=null) Destroy(echoRing);
                echoRing=Ring(echoPos+Vector3.up*.3f,.7f,Violet,.08f);
                StartCoroutine(Wave(position,Violet,1.3f,.42f));
                audioSource.PlayOneShot(notes[2]);
                message="Echo placed   ·   Q to recall through enemies";
                break;
            case "RECALLHIT": case "RECALL":
                StartCoroutine(Beam(before+Vector3.up,position+Vector3.up,Gold,.55f));
                StartCoroutine(Wave(result=="RECALLHIT" ? target.position : position,Gold,1.65f,.6f));
                audioSource.PlayOneShot(notes[1]);
                message=result=="RECALLHIT" ? "Backbeat   −"+damage+" HP" : "Returned to your echo";
                break;
            case "KNELL":
                StartCoroutine(Finale());
                message="Death Knell   −"+damage+" HP";
                break;
            case "NOECHO": message="Place an echo with Echo Step first"; break;
            case "COOLDOWN": message="Ability recharging"; break;
            case "UNPRIMED": message="Death Knell needs three Resonance marks"; break;
            case "RANGE": message="Move closer to ring Death Knell"; break;
            case "RESET": message="Training reset"; break;
            case "DOWN": message="Dummy down   ·   R to reset"; break;
        }
        if(result=="KNELL" || result=="RECALLHIT" || result=="CHIME" && marks==3) capture(result.ToLowerInvariant());
    }

    private LineRenderer Line(GameObject obj,Color tint,float width,int count)
    {
        var line=obj.AddComponent<LineRenderer>();
        line.sharedMaterial=glow; line.useWorldSpace=true;
        line.SetVertexCount(count); line.SetWidth(width,width); line.SetColors(tint,tint);
        return line;
    }

    private GameObject Ring(Vector3 centre,float radius,Color color,float width)
    {
        var obj=new GameObject("Bell wave");
        var line=Line(obj,color,width,41);
        Shape(line,centre,radius);
        return obj;
    }

    private static void Shape(LineRenderer line,Vector3 centre,float radius)
    {
        for(int i=0;i<=40;i++)
        {
            float a=i*Mathf.PI/20;
            line.SetPosition(i,centre+new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius));
        }
    }

    private IEnumerator Wave(Vector3 centre,Color color,float radius,float duration)
    {
        centre+=Vector3.up*.52f;
        var obj=Ring(centre,.1f,color,.1f);
        var line=obj.GetComponent<LineRenderer>();
        for(float t=0;t<duration;t+=Time.unscaledDeltaTime)
        {
            float k=t/duration;
            Shape(line,centre,radius*(.12f+.88f*k));
            Color c=color; c.a=1-k; line.SetColors(c,c);
            yield return null;
        }
        Destroy(obj);
    }

    private IEnumerator Beam(Vector3 from,Vector3 to,Color color,float duration)
    {
        var obj=new GameObject("Resonant filament");
        var line=Line(obj,color,.12f,2);
        for(float t=0;t<duration;t+=Time.unscaledDeltaTime)
        {
            float k=t/duration;
            line.SetPosition(0,Vector3.Lerp(from,to,Mathf.Max(0,k-.3f)));
            line.SetPosition(1,Vector3.Lerp(from,to,Mathf.Min(1,k*4)));
            line.SetWidth(.13f*(1-k),.05f); yield return null;
        }
        Destroy(obj);
    }

    private IEnumerator Finale()
    {
        StartCoroutine(Beam(target.position+Vector3.up*5,target.position+Vector3.up*.3f,Gold,.5f));
        for(int i=0;i<3;i++)
        {
            audioSource.PlayOneShot(notes[i+1]);
            StartCoroutine(Wave(target.position+Vector3.up*i*.15f,i==1 ? Mint : Gold,2.6f+i*.5f,.7f));
            yield return new WaitForSeconds(.09f);
        }
    }

    private GUIStyle label;
    private void Text(Rect rect,string text,int size,Color color,TextAnchor align)
    {
        if(label==null) label=new GUIStyle(GUI.skin.label);
        label.fontSize=size; label.normal.textColor=color; label.alignment=align;
        GUI.Label(rect,text,label);
    }
    private static void Fill(Rect r,Color c)
    {
        GUI.color=c; GUI.DrawTexture(r,Texture2D.whiteTexture); GUI.color=Color.white;
    }
    private static readonly Color Panel=new Color(.035f,.075f,.085f,.95f);
    private void OnGUI()
    {
        if(!active) return;
        GUI.depth=-150;
        Fill(new Rect(16,16,217,64),Panel); Fill(new Rect(16,16,3,64),Gold);
        Text(new Rect(31,18,185,33),"VESPER",24,Gold,TextAnchor.MiddleLeft);
        Text(new Rect(32,50,188,19),"The Bellkeeper",14,Mint,TextAnchor.MiddleLeft);
        Vector3 v=arena.WorldToScreenPoint(target.position+Vector3.up*2.48f);
        float y=Screen.height-v.y;
        Fill(new Rect(v.x-82,y-22,164,45),Panel);
        Text(new Rect(v.x-80,y-22,160,23),"Dummy   "+hp+" / "+maxHp,15,Color.white,TextAnchor.MiddleCenter);
        Fill(new Rect(v.x-67,y+2,134,4),Color.gray); Fill(new Rect(v.x-67,y+2,134*hp/maxHp,4),Mint);
        for(int i=0;i<3;i++) Fill(new Rect(v.x-31+i*23,y+11,17,5),i<marks ? Gold : new Color(.25f,.27f,.25f));
        if(marks>0) Text(new Rect(v.x+39,y+5,38,18),markTime.ToString("0")+"s",11,Gold,TextAnchor.MiddleCenter);
        float width=Mathf.Min(680,Screen.width-24),left=(Screen.width-width)/2,top=Screen.height-98;
        Text(new Rect(left,top-31,width,27),message,16,Color.white,TextAnchor.MiddleCenter);
        Fill(new Rect(left,top,width,57),Panel);
        Card(left,top,width/4,"1 / LMB","Chime",chimeCd,Mint);
        Card(left+width/4,top,width/4,"SPACE","Echo Step",stepCd,Violet);
        Card(left+2*width/4,top,width/4,"Q",echoTime>0 ? "Backbeat  "+echoTime.ToString("0.0") : "Backbeat",0,echoTime>0 ? Gold : Color.gray);
        Card(left+3*width/4,top,width/4,"F / RMB","Death Knell  "+marks+"/3",0,marks==3 ? Gold : Color.gray);
        Text(new Rect(left,top+60,width,25),"WASD  Move      ·      R  Reset dummy      ·      Esc  Exit",13,Color.white,TextAnchor.MiddleCenter);
    }
    private void Card(float x,float y,float w,string key,string name,float cd,Color color)
    {
        Fill(new Rect(x+3,y,w-6,2),color);
        Text(new Rect(x+4,y+6,w-8,18),key,12,color,TextAnchor.MiddleCenter);
        Text(new Rect(x+3,y+25,w-6,27),cd>.05f ? name+"  "+cd.ToString("0.0") : name,16,Color.white,TextAnchor.MiddleCenter);
    }
}
