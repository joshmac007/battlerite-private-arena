using UnityEngine;

// A shell-backed diver with a pearl diving helmet, swim fins and a glass harpoon.
public sealed class NacreModel : MonoBehaviour
{
    private Transform torso,leftArm,rightArm,leftLeg,rightLeg;
    private Material navy,shell,copper,glass,pearl;
    private float walk,castUntil;
    private string gesture;
    private Material Finish(Color c,bool lit=true)
    {
        var m=new Material(Shader.Find(lit ? "Legacy Shaders/Diffuse" : "Sprites/Default")); m.color=c; return m;
    }
    private Transform Joint(string name,Transform parent,float x,float y,float z)
    {
        var t=new GameObject(name).transform; t.SetParent(parent,false);t.localPosition=new Vector3(x,y,z);return t;
    }
    private Transform Piece(string name,PrimitiveType kind,Transform parent,Vector3 pos,Vector3 scale,Material material)
    {
        GameObject o=GameObject.CreatePrimitive(kind);o.name=name;Destroy(o.GetComponent<Collider>());
        var t=o.transform;t.SetParent(parent,false);t.localPosition=pos;t.localScale=scale;
        o.GetComponent<Renderer>().sharedMaterial=material;return t;
    }
    private void Awake()
    {
        navy=Finish(new Color(.09f,.16f,.29f)); shell=Finish(new Color(.85f,.68f,.70f));
        copper=Finish(new Color(.67f,.37f,.24f)); glass=Finish(new Color(.16f,.82f,.98f),false);
        pearl=Finish(new Color(.86f,1f,1f),false);
        torso=Joint("Pressure suit",transform,0,0,0);
        Piece("Jacket",PrimitiveType.Capsule,torso,new Vector3(0,1.03f,0),new Vector3(.73f,.44f,.55f),navy);
        Piece("Helmet collar",PrimitiveType.Cylinder,torso,new Vector3(0,1.37f,0),new Vector3(.77f,.08f,.66f),copper);
        Piece("Pearl helmet",PrimitiveType.Sphere,torso,new Vector3(0,1.66f,.06f),new Vector3(.79f,.72f,.72f),shell);
        Piece("Faceplate rim",PrimitiveType.Sphere,torso,new Vector3(0,1.63f,.32f),new Vector3(.56f,.52f,.23f),copper);
        Piece("Deepwater lens",PrimitiveType.Sphere,torso,new Vector3(0,1.64f,.40f),new Vector3(.45f,.41f,.15f),glass);
        Piece("Beacon",PrimitiveType.Sphere,torso,new Vector3(.28f,1.93f,0),Vector3.one*.15f,pearl);
        Transform fan=Joint("Scallop carapace",torso,0,1.09f,-.24f);
        for(int i=-3;i<=3;i++)
        {
            var rib=Joint("Shell lobe",fan,0,0,0);
            rib.localRotation=Quaternion.Euler(-15,0,i*18);
            Piece("Fluted plate",PrimitiveType.Sphere,rib,new Vector3(0,.47f,-.08f),
                new Vector3(.27f,.99f,.21f),shell);
            Piece("Ridge",PrimitiveType.Capsule,rib,new Vector3(0,.48f,-.17f),new Vector3(.042f,.38f,.042f),copper);
        }
        for(int i=-1;i<=1;i+=2)
        {
            Transform arm=Joint("Arm",torso,.44f*i,1.30f,0);
            Piece("Shoulder",PrimitiveType.Sphere,arm,Vector3.zero,new Vector3(.38f,.32f,.38f),shell);
            Piece("Glove",PrimitiveType.Capsule,arm,new Vector3(0,-.30f,.03f),new Vector3(.21f,.25f,.21f),navy);
            if(i==1)
            {
                rightArm=arm; var lance=Joint("Harpoon",arm,0,-.45f,.12f);
                lance.localRotation=Quaternion.Euler(64,0,-8);
                Piece("Shaft",PrimitiveType.Cylinder,lance,new Vector3(0,.43f,0),new Vector3(.075f,.59f,.075f),copper);
                var tip=Piece("Glass blade",PrimitiveType.Cube,lance,new Vector3(0,1.02f,0),new Vector3(.17f,.43f,.11f),glass);
                tip.localRotation=Quaternion.Euler(0,30,12);
            }
            else
            {
                leftArm=arm;
                Piece("Buckler",PrimitiveType.Sphere,arm,new Vector3(-.12f,-.25f,.02f),new Vector3(.25f,.60f,.55f),shell);
            }
            Transform leg=Joint("Leg",transform,i*.22f,.77f,0);
            Piece("Boot",PrimitiveType.Capsule,leg,new Vector3(0,-.30f,0),new Vector3(.26f,.24f,.26f),navy);
            Piece("Flipper",PrimitiveType.Sphere,leg,new Vector3(0,-.58f,.15f),new Vector3(.32f,.16f,.65f),glass);
            if(i==1)rightLeg=leg;else leftLeg=leg;
        }
    }
    public void Locomotion(float speed){walk=Mathf.Clamp01(speed/3);}
    public void Cast(string style){gesture=style;castUntil=Time.time+.48f;}
    private void Update()
    {
        float stride=Mathf.Sin(Time.time*10)*walk;
        float pulse=Mathf.Sin(Mathf.PI*Mathf.Clamp01((castUntil-Time.time)/.48f));
        torso.localPosition=Vector3.up*(Mathf.Abs(stride)*.08f+Mathf.Sin(Time.time*2)*.025f);
        leftLeg.localRotation=Quaternion.Euler(32*stride,0,0);
        rightLeg.localRotation=Quaternion.Euler(-32*stride,0,0);
        rightArm.localRotation=Quaternion.Euler(14*stride-80*pulse,0,-9);
        leftArm.localRotation=Quaternion.Euler(-14*stride-(gesture=="ward"?100:24)*pulse,0,14+18*pulse);
    }
}
