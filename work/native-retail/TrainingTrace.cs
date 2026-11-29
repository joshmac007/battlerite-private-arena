using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;

public static class TrainingTrace
{
    private static readonly bool enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-traceTrainingObjects") >= 0;
    private static readonly HashSet<int> types = new HashSet<int>();
    private static readonly Dictionary<GameObjectId,string> health = new Dictionary<GameObjectId,string>();
    private static MethodInfo lookup;

    public static void Observe(GameObjectTypeId type, GameClient world, GameObjectId entity)
    {
        TrainingWireProfile.Dummy(type, world, entity);
        if (!enabled) return;
        lock (types)
        {
            if (types.Add(type.Id)) File.AppendAllText("training-objects.txt", "type " + type.Id + Environment.NewLine);
            if (type.Id != 402645651) return;
            if (lookup == null)
            {
                foreach (var m in typeof(GameClient).BaseType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    var p = m.GetParameters();
                    if (m.Name == "TryGetState" && !m.IsGenericMethod && p.Length == 3 &&
                        p[0].ParameterType == typeof(GameObjectId) && p[1].ParameterType == typeof(string) &&
                        p[2].ParameterType == typeof(GameValue).MakeByRefType()) { lookup = m; break; }
                }
            }
            if (lookup == null) return;
            object[] args = {entity, "Health", null};
            if (!(bool)lookup.Invoke(world, args)) return;
            string current = args[2].ToString();
            string previous;
            if (health.TryGetValue(entity, out previous) && previous == current) return;
            health[entity] = current;
            File.AppendAllText("training-health.txt", entity.Index + "/" + entity.Generation + " " + current + Environment.NewLine);
        }
    }
}
