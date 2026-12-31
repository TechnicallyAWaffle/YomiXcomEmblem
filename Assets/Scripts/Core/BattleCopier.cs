using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace TacticsGame.Core
{
    /// <summary>
    /// Copies a running battle, object by object (BattleSimulation.Fork): everything reachable from it that can change gets a
    /// copy of its own, joined up the same way (two things that held the same unit hold the same copy of it), scheduled
    /// calls and rule handlers included. New battle state needs nothing added here.
    /// Shared with the original, not copied: assets, plain data (a Core class marked [Serializable]: an asset's StatusSpec, the
    /// rules, a journaled call; live state is never marked so), the stateless behaviors and rule modules, the map, and
    /// whatever belongs to neither Core nor .NET (the scene's paths and views).
    /// </summary>
    internal class BattleCopier
    {
        private const BindingFlags OwnFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private enum Kind { Shared, Object, Array, Delegate, Keyed }

        /// <summary>How objects of one type are copied: worked out once.</summary>
        private class Plan
        {
            public Kind Kind;
            public FieldInfo[] Fields;   // the ones that may hold something to copy: the rest come with MemberwiseClone
            public MethodInfo Add;       // Keyed, a set: its Add
        }

        private class ByReference : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
            int IEqualityComparer<object>.GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        private static readonly Dictionary<Type, Plan> plans = new Dictionary<Type, Plan>();
        private static readonly Func<object, object> shallow = (Func<object, object>)Delegate.CreateDelegate(typeof(Func<object, object>),
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic));

        private readonly Dictionary<object, object> copies = new Dictionary<object, object>(new ByReference());

        /// <summary>Wherever 'original' is held, the copy holds 'instead' (itself: shared; null: nothing).</summary>
        public void Replace(object original, object instead) { if (original != null) copies[original] = instead; }

        /// <summary>The copy made of 'original', or itself if there was none to make.</summary>
        public object CopyMade(object original) { object copy; return copies.TryGetValue(original, out copy) ? copy : original; }

        public T Copy<T>(T original) where T : class { return (T)CopyOf(original); }

        private object CopyOf(object o)
        {
            if (o == null) return null;
            var plan = PlanFor(o.GetType());
            object copy;
            if (copies.TryGetValue(o, out copy)) return copy;
            switch (plan.Kind)
            {
                case Kind.Array: return CopyArray((Array)o);
                case Kind.Delegate: return CopyDelegate((Delegate)o);
                case Kind.Keyed: return CopyKeyed(o, plan);
                case Kind.Object:
                    copies[o] = copy = shallow(o);
                    CopyFields(copy, plan);
                    return copy;
                default: return o;
            }
        }

        /// <summary>'copy' holds what the original does: give it copies of its own.</summary>
        private void CopyFields(object copy, Plan plan)
        {
            foreach (var f in plan.Fields)
            {
                object held = f.GetValue(copy);
                if (held == null) continue;
                object own = CopyOf(held);
                if (!ReferenceEquals(own, held)) f.SetValue(copy, own);
            }
        }

        private object CopyArray(Array from)
        {
            var to = (Array)from.Clone();
            copies[from] = to;
            if (IsPlain(from.GetType().GetElementType())) return to;
            if (from.Rank != 1) throw new NotSupportedException("BattleCopier: an array of several dimensions holding objects");
            var held = to as object[];
            if (held != null) { for (int i = 0; i < held.Length; i++) if (held[i] != null) held[i] = CopyOf(held[i]); }
            else for (int i = 0; i < to.Length; i++) to.SetValue(CopyOf(to.GetValue(i)), i);
            return to;
        }

        /// <summary>A handler or a scheduled call: the same method, on the copy of what it was made on (a lambda's captured variables).</summary>
        private object CopyDelegate(Delegate from)
        {
            var parts = from.GetInvocationList();
            bool changed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                object target = parts[i].Target, own = CopyOf(target);
                if (ReferenceEquals(own, target)) continue;
                parts[i] = Delegate.CreateDelegate(from.GetType(), own, parts[i].Method);
                changed = true;
            }
            object copy;
            if (copies.TryGetValue(from, out copy)) return copy;   // what it was made on holds it too
            return copies[from] = changed ? Delegate.Combine(parts) : from;
        }

        /// <summary>A dictionary or set whose keys get copies: filled again, as a copied key hashes differently.</summary>
        private object CopyKeyed(object from, Plan plan)
        {
            object to = Activator.CreateInstance(from.GetType());
            copies[from] = to;
            var dictionary = from as IDictionary;
            if (dictionary != null) foreach (DictionaryEntry e in dictionary) ((IDictionary)to).Add(CopyOf(e.Key), CopyOf(e.Value));
            else foreach (object item in (IEnumerable)from) plan.Add.Invoke(to, new[] { CopyOf(item) });
            return to;
        }

        // ------------------------------------------------------------------ what a type needs

        private static Plan PlanFor(Type type)
        {
            Plan plan;
            if (plans.TryGetValue(type, out plan)) return plan;
            plan = new Plan();
            if (IsShared(type)) plan.Kind = Kind.Shared;
            else if (type.IsArray) plan.Kind = Kind.Array;
            else if (typeof(Delegate).IsAssignableFrom(type)) plan.Kind = Kind.Delegate;
            else if (KeysAreCopied(type)) { plan.Kind = Kind.Keyed; plan.Add = type.GetMethod("Add"); }
            else
            {
                var fields = new List<FieldInfo>();
                for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                    foreach (var f in t.GetFields(OwnFields)) if (!IsPlain(f.FieldType)) fields.Add(f);
                plan.Fields = fields.ToArray();
                plan.Kind = fields.Count == 0 && (type.IsValueType || IsStateless(type)) ? Kind.Shared : Kind.Object;
            }
            return plans[type] = plan;
        }

        private static bool IsStateless(Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType) if (t.GetFields(OwnFields).Length > 0) return false;
            return true;
        }

        private static bool KeysAreCopied(Type type)
        {
            if (!type.IsGenericType) return false;
            var made = type.GetGenericTypeDefinition();
            return (made == typeof(Dictionary<,>) || made == typeof(HashSet<>)) && !IsPlain(type.GetGenericArguments()[0]);
        }

        /// <summary>Can nothing held as a 'type' need a copy? (Not so for an open one, such as an interface: what is held decides.)</summary>
        private static bool IsPlain(Type type)
        {
            if (type.IsPrimitive || type.IsEnum || type.IsPointer) return true;
            if (!type.IsValueType) return IsShared(type);
            foreach (var f in type.GetFields(OwnFields)) if (!IsPlain(f.FieldType)) return false;
            return true;
        }

        private static bool IsShared(Type type)
        {
            if (type == typeof(string) || typeof(MemberInfo).IsAssignableFrom(type) || typeof(UnityEngine.Object).IsAssignableFrom(type)) return true;
            if (typeof(ActionBehavior).IsAssignableFrom(type) || typeof(RuleModule).IsAssignableFrom(type)) return true;
            if (type == typeof(TerrainMap) || typeof(IPathService).IsAssignableFrom(type) || typeof(IStaticOcclusion).IsAssignableFrom(type)) return true;
            if (type.IsArray) return false;
            if (type.Assembly == typeof(BattleCopier).Assembly) return type.IsClass && (type.Attributes & TypeAttributes.Serializable) != 0;
            if (type.IsInterface) return false;
            return !IsDotNet(type) || IsComparer(type);
        }

        private static bool IsDotNet(Type type)
        {
            string name = type.Assembly.GetName().Name;
            return name == "mscorlib" || name == "netstandard" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal);
        }

        private static bool IsComparer(Type type)
        {
            foreach (var i in type.GetInterfaces())
                if (i == typeof(IComparer) || i == typeof(IEqualityComparer) || (i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(IComparer<>) || i.GetGenericTypeDefinition() == typeof(IEqualityComparer<>)))) return true;
            return false;
        }
    }
}
