using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class OfflineTraining : MonoBehaviour
{
    private readonly Dictionary<string,AssetBundle> loaded = new Dictionary<string,AssetBundle>();
    private readonly Dictionary<string,string> roles = new Dictionary<string,string>();
    private Camera arenaCamera;
    private GameObject dummy, hero;
    private TcpClient connection;
    private StreamReader reader;
    private StreamWriter writer;
    private string status = "Loading Training";
    private float health, maximum, strikeRange, strikeSpeed;
    private string strikeName;
    private string potionName;
    private float potionRange, potionSpeed;
    private bool ready;
    private VesperController vesper;
    private bool privateArena;
    private float flash;
    private string runFolder;
    private RetailRig.Catalog retail;
    private readonly CultureInfo culture = CultureInfo.InvariantCulture;
    private GUIStyle title, value;

    private IEnumerator Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        int flag = Array.IndexOf(args, "-trainingRun");
        if (flag < 0 || flag + 1 >= args.Length) yield break;
        runFolder = Path.GetFullPath(args[flag + 1]);
        Debug.Log("Offline Training component started");
        DontDestroyOnLoad(gameObject);
        Application.runInBackground = true;
        string root = Path.GetDirectoryName(Application.dataPath);
        foreach (string line in File.ReadAllLines(Path.Combine(root, "training-roles.txt")))
        {
            string[] parts = line.Split('=');
            roles.Add(parts[0], parts[1]);
        }
        int count = 0;
        foreach (string filename in File.ReadAllLines(Path.Combine(root, "training-bundles.txt")))
        {
            AssetBundle bundle = AssetBundle.LoadFromFile(Path.Combine(Path.Combine(root, "bundles"), filename));
            if (bundle == null) throw new InvalidDataException("Required bundle " + filename);
            loaded.Add(filename,bundle);
            if (++count % 8 == 0) yield return null;
        }
        string scenePath = loaded[roles["scene"]].GetAllScenePaths()[0];
        Debug.Log("Loading Training scene " + scenePath);
        yield return SceneManager.LoadSceneAsync(Path.GetFileNameWithoutExtension(scenePath), LoadSceneMode.Single);
        yield return null;
        privateArena=File.Exists(Path.Combine(runFolder,"arena-mode"));
        if(privateArena)
        {
            retail=JsonUtility.FromJson<RetailRig.Catalog>(File.ReadAllText(Path.Combine(root,"arena-models.json")));
            var match=gameObject.AddComponent<PrivateArena>();
            match.Begin(runFolder,delegate(string name) { StartCoroutine(Capture("arena-"+name)); },
                RetailRig.Asset<GameObject>(loaded[roles["select"]],"ChampionSelectView"),BuildRetail);
            yield break;
        }
        connection = new TcpClient();
        connection.Connect(IPAddress.Loopback, 25491);
        connection.ReceiveTimeout = 2000;
        connection.SendTimeout = 2000;
        reader = new StreamReader(connection.GetStream());
        writer = new StreamWriter(connection.GetStream());
        writer.AutoFlush = true;
        bool bellkeeper=File.Exists(Path.Combine(runFolder,"vesper.json"));
        string[] spawn = Request(bellkeeper ? "ENTER VESPER" : "SPAWN");
        if (spawn.Length!=(bellkeeper ? 9 : 11) || spawn[0]!="WORLD" || (bellkeeper && spawn[1]!="VESPER"))
            throw new InvalidDataException("No Training world");
        Vector3 player = Position(spawn[2],spawn[3]);
        Vector3 target = Position(spawn[4],spawn[5]);
        health = float.Parse(spawn[6],culture); maximum = float.Parse(spawn[7],culture);
        dummy = Model("dummy","targetdummies_standard_lod00_rig.fbx",target);
        if (bellkeeper)
        {
            hero=new GameObject("Vesper the Bellkeeper");
            hero.transform.position=player;
            hero.AddComponent<VesperModel>();
        }
        else
        {
            strikeRange = float.Parse(spawn[8],culture);
            strikeSpeed = float.Parse(spawn[9],culture);
            strikeName = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(spawn[10]));
            string[] potion = Request("POTION_INFO");
            if (potion.Length != 4 || potion[0] != "POTION") throw new InvalidDataException("No healing potion");
            potionRange = float.Parse(potion[1],culture);
            potionSpeed = float.Parse(potion[2],culture);
            potionName = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(potion[3]));
            hero = Model("hero","alchemist_standard_lod00_rig.fbx",player);
        }
        dummy.transform.LookAt(hero.transform);
        hero.transform.LookAt(dummy.transform);
        foreach (Camera cam in Camera.allCameras) cam.enabled = false;
        arenaCamera = new GameObject("Offline Training camera").AddComponent<Camera>();
        Vector3 centre = (player+target)*0.5f;
        arenaCamera.transform.position = centre + new Vector3(0,10,-8);
        arenaCamera.transform.LookAt(centre);
        arenaCamera.orthographic = true;
        arenaCamera.orthographicSize = 5.5f;
        arenaCamera.depth = 100;
        var light = new GameObject("Training light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.8f;
        light.transform.rotation = Quaternion.Euler(55,-20,0);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.70f,0.70f,0.75f);
        if (bellkeeper)
        {
            vesper=gameObject.AddComponent<VesperController>();
            vesper.Begin(hero,dummy,arenaCamera,Request,health,maximum,float.Parse(spawn[8],culture),
                        delegate(string name) { StartCoroutine(Capture("vesper-"+name)); });
            yield return new WaitForSeconds(1.5f);
            yield return Capture("vesper-start");
            yield break;
        }
        ready = true;
        status = "Dummy ready";
        Debug.Log("Training ready scene=" + SceneManager.GetActiveScene().name + " dummy=" + dummy.name + " health=" + health);
        yield return new WaitForSeconds(1.5f);
        if (health != maximum) yield break;
        yield return Capture("training-start");
    }

    private Vector3 Position(string x,string z)
    {
        return new Vector3(float.Parse(x,culture),0,float.Parse(z,culture));
    }

    private void BuildRetail(string id,Transform parent)
    {
        var entry=Array.Find(retail.models,e=>e.id==id);
        string dir=Path.Combine(Path.GetDirectoryName(Application.dataPath),"bundles");
        foreach(string key in entry.bundles)
        {
            if(!loaded.ContainsKey(key))loaded.Add(key,AssetBundle.LoadFromFile(Path.Combine(dir,key)));
        }
        var rig=parent.gameObject.AddComponent<RetailRig>();
        var prefab=RetailRig.Asset<GameObject>(loaded[entry.paths[0]],entry.names[0]);
        rig.body=(GameObject)Instantiate(prefab);
        rig.body.transform.SetParent(parent,false);
        rig.body.SetActive(true);
        var material=new Material(Shader.Find("Legacy Shaders/Diffuse"));
        material.mainTexture=RetailRig.Asset<Texture2D>(loaded[entry.paths[1]],entry.names[1]);
        foreach(var skin in rig.body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mats=skin.sharedMaterials;
            for(int i=0;i<mats.Length;i++)mats[i]=material;
            skin.sharedMaterials=mats;
        }
        if(entry.paths[2].Length>0)rig.idle=RetailRig.Asset<AnimationClip>(loaded[entry.paths[2]],entry.names[2]);
        if(entry.paths[3].Length>0)rig.run=RetailRig.Asset<AnimationClip>(loaded[entry.paths[3]],entry.names[3]);
        Debug.Log("Retail rig loaded "+id+" model="+rig.body.name+" idle="+(rig.idle!=null)+" run="+(rig.run!=null));
    }

    private GameObject Model(string role,string suffix,Vector3 position)
    {
        var bundle = loaded[roles[role]];
        foreach(string path in bundle.GetAllAssetNames())
        {
            if (!path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)) continue;
            var prefab=bundle.LoadAsset<GameObject>(path);
            var instance=(GameObject)Instantiate(prefab,position,Quaternion.identity);
            instance.SetActive(true);
            string diffuse = role == "dummy" ? "targetdummies_diffuse01" : "alchemist_standard_diffuse01";
            AssetBundle textures = loaded[roles[role+"Texture"]];
            foreach (string asset in textures.GetAllAssetNames())
            {
                if (Path.GetFileNameWithoutExtension(asset) != diffuse) continue;
                var material = new Material(Shader.Find("Legacy Shaders/Diffuse"));
                material.mainTexture = textures.LoadAsset<Texture2D>(asset);
                foreach (var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var materials=skin.sharedMaterials;
                    for (int i=0;i<materials.Length;i++) materials[i]=material;
                    skin.sharedMaterials=materials;
                }
                Debug.Log("Training model texture " + diffuse + ": " + material.mainTexture.name);
                break;
            }
            return instance;
        }
        throw new FileNotFoundException(suffix);
    }

    private string[] Request(string command)
    {
        writer.WriteLine(command);
        string response=reader.ReadLine();
        if (response == null) throw new EndOfStreamException();
        return response.Split(' ');
    }

    private void Update()
    {
        if (!ready) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { Application.Quit(); return; }
        bool usePotion = Input.GetKeyDown(KeyCode.Q) || Input.GetMouseButtonDown(1);
        bool key = usePotion ? Input.GetKeyDown(KeyCode.Q) : Input.GetKeyDown(KeyCode.Space);
        if (!usePotion && !key && !Input.GetMouseButtonDown(0)) return;
        Vector3 point = dummy.transform.position;
        if (!key)
        {
            Ray ray = arenaCamera.ScreenPointToRay(Input.mousePosition);
            float distance;
            if (!new Plane(Vector3.up,Vector3.zero).Raycast(ray,out distance)) return;
            point = ray.GetPoint(distance);
        }
        Vector3 delta = point - hero.transform.position;
        if (delta.sqrMagnitude < 0.0001f) return;
        hero.transform.rotation = Quaternion.LookRotation(delta);
        string command = usePotion ? "POTION" : "STRIKE";
        string[] hit = Request(string.Format(culture,"{0} {1:R} {2:R}",command,delta.x,delta.z));
        if (hit.Length!=2) throw new InvalidDataException("Invalid strike response");
        float previousHealth=health;
        health=float.Parse(hit[1],culture);
        StartCoroutine(ShowCast(delta,hit[0]=="HIT",usePotion));
        flash=Time.unscaledTime+0.5f;
        string abilityName = usePotion ? potionName : strikeName;
        string action = usePotion ? " healed for " : " hit for ";
        status=hit[0]=="MISS" ? abilityName + " missed" : abilityName + action + Mathf.Abs(previousHealth-health).ToString("0.##",culture);
        Debug.Log("Training input=" + (key ? (usePotion ? "Q" : "Space") : "Mouse") + " server=" + hit[0] + " health=" + health);
        StartCoroutine(Capture("training-cast"));
    }

    private IEnumerator ShowCast(Vector3 delta,bool hit,bool usePotion)
    {
        var bolt=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(bolt.GetComponent<Collider>());
        bolt.transform.localScale=new Vector3(0.22f,0.22f,0.44f);
        bolt.transform.rotation=Quaternion.LookRotation(delta);
        var material=new Material(Shader.Find("Sprites/Default"));
        material.color=usePotion ? new Color(0.35f,1f,0.4f) : new Color(0.24f,0.95f,1f);
        bolt.GetComponent<Renderer>().sharedMaterial=material;
        Vector3 origin=hero.transform.position+Vector3.up;
        Vector3 end=usePotion ? hero.transform.position+Vector3.ClampMagnitude(delta,potionRange) :
            (hit ? dummy.transform.position+Vector3.up : origin+delta.normalized*strikeRange);
        float duration=Vector3.Distance(origin,end)/(usePotion ? potionSpeed : strikeSpeed);
        float start=Time.unscaledTime;
        while(Time.unscaledTime-start < duration)
        {
            float t=(Time.unscaledTime-start)/duration;
            bolt.transform.position=Vector3.Lerp(origin,end,t);
            if (usePotion) bolt.transform.position += Vector3.up*(4*t*(1-t));
            yield return null;
        }
        Destroy(bolt);
        Destroy(material);
    }

    private IEnumerator Capture(string name)
    {
        if(name=="arena-selection")yield return new WaitForSeconds(.8f);
        if (name=="training-cast" || name.StartsWith("vesper-")) yield return new WaitForSeconds(0.12f);
        yield return new WaitForEndOfFrame();
        Texture2D image = new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(runFolder,name+".png"),image.EncodeToPNG());
        Destroy(image);
    }

    private void OnGUI()
    {
        if (runFolder == null || vesper!=null || privateArena) return;
        GUI.depth = -100;
        if(title==null)
        {
            title=new GUIStyle(GUI.skin.box); title.fontSize=18;
            value=new GUIStyle(GUI.skin.box); value.fontSize=15;
        }
        GUI.Box(new Rect(12,12,175,32),"Offline Training",title);
        if (!ready) return;
        Vector3 anchor=arenaCamera.WorldToScreenPoint(dummy.transform.position+Vector3.up*2.4f);
        GUI.color = flash > Time.unscaledTime ? new Color(1,0.8f,0.4f) : Color.white;
        GUI.Box(new Rect(anchor.x-86,Screen.height-anchor.y-18,172,32),
                "Dummy   " + health + " / " + maximum,value);
        GUI.color = new Color(0.12f,0.14f,0.15f);
        GUI.DrawTexture(new Rect(anchor.x-68,Screen.height-anchor.y+10,136,4),Texture2D.whiteTexture);
        GUI.color = new Color(0.43f,0.83f,0.49f);
        GUI.DrawTexture(new Rect(anchor.x-68,Screen.height-anchor.y+10,136f*health/maximum,4),Texture2D.whiteTexture);
        GUI.color=Color.white;
        GUI.Box(new Rect((Screen.width-370)/2,Screen.height-45,370,32),status,value);
        GUI.Box(new Rect((Screen.width-460)/2,Screen.height-74,460,26),"Space / left click: bolt     Q / right click: potion",value);
    }
    private void OnDestroy() { if (connection != null) connection.Close(); }
}
