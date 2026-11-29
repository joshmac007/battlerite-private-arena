using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;

public sealed class LocalReplay : MonoBehaviour
{
    private static LocalReplay active;
    private object picker;
    private Type manager;
    private string replay;
    private float deadline;
    private int stage;
    private int frame;
    public static void Register(object home)
    {
        if (active != null) return;
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-watchLocalReplay");
        if (index < 0 || index + 1 >= args.Length) return;
        string name = args[index + 1];
        if (name != Path.GetFileName(name) || !File.Exists(Path.Combine("Battlerite/ClientReplays", name + ".clientreplay"))) return;
        GameObject runner = new GameObject("Local replay launcher");
        DontDestroyOnLoad(runner);
        active = runner.AddComponent<LocalReplay>();
        active.replay = name;
        active.manager = home.GetType().Assembly.GetType("StunGUI.ViewManager", true);
        active.deadline = Time.realtimeSinceStartup + 6f;
        Application.runInBackground = true;
        Debug.Log("Local replay launcher ready.");
    }
    public static void ObservePicker(object binding)
    {
        if (active != null) active.picker = binding;
    }
    private void Update()
    {
        if (Time.realtimeSinceStartup < deadline || manager == null) return;
        try
        {
            if (stage == 0)
            {
                var show = manager.GetMethod("PushPopup");
                var location = Enum.Parse(show.GetParameters()[0].ParameterType, "SelectReplayPopup");
                stage = 1;
                show.Invoke(null, new object[] {location, null});
                Debug.Log("Opened native local replay browser.");
            }
            else if (stage == 1 && picker != null)
            {
                var type = picker.GetType();
                var data = (IEnumerable)type.GetField("_ReplayData", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(picker);
                foreach (var item in data)
                {
                    var record = item.GetType();
                    var path = (string)record.GetField("Path").GetValue(item);
                    if (Path.GetFileNameWithoutExtension(path) != replay) continue;
                    var id = record.GetField("ID").GetValue(item);
                    type.GetMethod("ReplayClicked").Invoke(picker, new object[] {id});
                    stage = 2;
                    type.GetMethod("EditReplay").Invoke(picker, null);
                    Debug.Log("Opened selected local recording through the native replay browser.");
                    break;
                }
            }
            else if (stage == 2)
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureLocalReplay") < 0 || frame >= 12) { enabled = false; return; }
                Application.CaptureScreenshot("local-replay-" + (++frame) + ".png");
            }
            deadline = Time.realtimeSinceStartup + (stage == 2 ? 5f : .3f);
        }
        catch (Exception ex) { enabled = false; Debug.LogException(ex); }
    }
}
