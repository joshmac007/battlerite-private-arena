using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public sealed class ArenaSelection : MonoBehaviour
{
    [Serializable] public class Champion { public string id,name; public string[] rites,details,abilities; }
    [Serializable] public class Choices { public Champion[] champions; public string initial; public string[] rites; }
    private Choices choices;
    private int selected,first,second;
    private Canvas canvas;
    private Text heading,subtitle,skills,room;
    private Image[] cards,riteCards;
    private Text[] riteText;
    private Font font;
    private Color normal=new Color(.11f,.15f,.20f), selectedColor=new Color(.12f,.46f,.42f);
    public bool confirmed;
    public Champion Current { get{return choices.champions[selected];} }
    public string[] Rites { get{return new[]{Current.rites[first],Current.rites[second]};} }

    private static void Place(RectTransform r,Transform parent,float x,float y,float w,float h)
    {
        r.SetParent(parent,false);r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
        r.localScale=Vector3.one;r.localRotation=Quaternion.identity;
        r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
    }
    private RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
        Place(r,parent,x,y,w,h);return r;
    }
    private Text Label(Transform parent,string value,float x,float y,float w,float h,int size)
    {
        var t=Rect("Label",parent,x,y,w,h).gameObject.AddComponent<Text>();
        t.font=font;t.text=value;t.fontSize=size;t.color=Color.white;
        t.alignment=TextAnchor.MiddleLeft;t.raycastTarget=false;return t;
    }
    private Image Button(Transform parent,string value,float x,float y,float w,float h,Action click,out Text text)
    {
        var r=Rect(value,parent,x,y,w,h);
        var bg=r.gameObject.AddComponent<Image>();bg.color=normal;
        var b=r.gameObject.AddComponent<Button>();b.targetGraphic=bg;b.onClick.AddListener(()=>click());
        text=Label(r,value,8,0,w-16,h,15);return bg;
    }
    private RectTransform Native(Transform root,string name,Transform panel,float x,float y,float w,float h)
    {
        foreach(var r in root.GetComponentsInChildren<RectTransform>(true))
        {
            if(r.name!=name)continue;
            for(int i=0;i<r.childCount;i++)r.GetChild(i).gameObject.SetActive(false);
            Place(r,panel,x,y,w,h);r.gameObject.SetActive(true);return r;
        }
        throw new InvalidDataException("ChampionSelectView is missing "+name);
    }
    public void Begin(string file,GameObject prefab)
    {
        choices=JsonUtility.FromJson<Choices>(File.ReadAllText(file));
        selected=Array.FindIndex(choices.champions,c=>c.id==choices.initial);
        first=Array.IndexOf(Current.rites,choices.rites[0]);second=Array.IndexOf(Current.rites,choices.rites[1]);
        font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        var surface=new GameObject("Private lobby canvas",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        DontDestroyOnLoad(surface);
        canvas=surface.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=31000;
        var scaler=surface.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(960,720);scaler.matchWidthOrHeight=.5f;
        var bank=new GameObject("Dormant template");bank.SetActive(false);
        var native=(GameObject)Instantiate(prefab,bank.transform,false);
        foreach(var b in native.GetComponentsInChildren<Behaviour>(true))if(b!=null)b.enabled=false;
        for(int i=0;i<native.transform.childCount;i++)native.transform.GetChild(i).gameObject.SetActive(false);
        var panel=native.GetComponent<RectTransform>();panel.SetParent(surface.transform,false);
        panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,.5f);
        panel.anchoredPosition3D=Vector3.zero;panel.sizeDelta=new Vector2(900,600);panel.localScale=Vector3.one;
        panel.localRotation=Quaternion.identity;
        native.SetActive(true);var bg=native.AddComponent<Image>();bg.color=new Color(.045f,.065f,.09f,.97f);
        var header=Native(panel,"ChampionName",panel,24,12,610,48);
        heading=Label(header,"",0,0,610,48,29);
        var grid=Native(panel,"RangedLayout",panel,24,80,512,390);
        cards=new Image[choices.champions.Length];Text ignored;
        for(int i=0;i<cards.Length;i++)
        {
            int index=i;
            cards[i]=Button(grid,choices.champions[i].name,(i%4)*125,(i/4)*44,120,39,()=>Select(index),out ignored);
        }
        var details=Native(panel,"SupportLayout",panel,550,80,326,460);
        subtitle=Label(details,"",0,0,326,30,21);
        skills=Label(details,"",0,37,326,110,15);
        Label(details,"Choose two battlerites   [1–4]",0,154,320,33,18);
        riteCards=new Image[4];riteText=new Text[4];
        for(int i=0;i<4;i++)
        {
            int index=i;riteCards[i]=Button(details,"",0,192+i*54,325,50,()=>Pick(index),out riteText[i]);
        }
        var accept=Native(panel,"AcceptButton",panel,550,523,325,49);
        Button(accept,"Lock in champion   [Enter]",0,0,325,49,()=>confirmed=true,out ignored);
        room=Label(panel,"",24,506,510,80,16);
        Destroy(bank);
        if(EventSystem.current==null)new GameObject("Private lobby input",typeof(EventSystem),typeof(StandaloneInputModule));
        Refresh();
        Debug.Log("Mounted retail ChampionSelectView with "+cards.Length+" champions");
    }
    private void Select(int index){selected=index;first=0;second=1;Refresh();}
    private void Pick(int i){if(i!=first && i!=second){first=second;second=i;Refresh();}}
    private void Refresh()
    {
        heading.text="Choose your champion";subtitle.text=Current.name;
        skills.text=string.Join("    ·    ",Current.abilities);
        for(int i=0;i<cards.Length;i++)cards[i].color=i==selected?selectedColor:normal;
        for(int i=0;i<4;i++){riteCards[i].color=i==first||i==second?selectedColor:normal;riteText[i].text=Current.details[i];}
    }
    public void Show(bool show,string status)
    {
        canvas.gameObject.SetActive(show);room.text=status;
        if(!show)return;
        if(Input.GetKeyDown(KeyCode.RightArrow))Select((selected+1)%cards.Length);
        if(Input.GetKeyDown(KeyCode.LeftArrow))Select((selected+cards.Length-1)%cards.Length);
        for(int i=0;i<4;i++)if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i)))Pick(i);
        if(Input.GetKeyDown(KeyCode.Return))confirmed=true;
    }
}
