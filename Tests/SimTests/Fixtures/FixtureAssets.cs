using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stands in for the asset store for the test kits (TestKits): one object per path, made and initialised the first time
/// it is asked for, so building a kit twice returns the same units.
/// </summary>
public static class FixtureAssets
{
    /// <summary>Nothing to save outside Unity.</summary>
    internal static void MarkDirty(UnityEngine.Object o) { }

    static readonly Dictionary<string, ScriptableObject> assets = new Dictionary<string, ScriptableObject>();

    internal static T GetOrCreate<T>(string path, Action<T> init) where T : ScriptableObject
    {
        ScriptableObject existing;
        if (assets.TryGetValue(path, out existing)) return (T)existing;
        var o = Fake.Make<T>();
        init(o);
        assets[path] = o;
        return o;
    }
}
