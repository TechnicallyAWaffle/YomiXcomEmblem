using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static ActionDefinition OldFind(Unit u, string behaviorId) { return u.Actions.FirstOrDefault(a => a.BehaviorId == behaviorId); }

    static void Phase4Tests()
    {
        Console.WriteLine("\nPhase 4: AI finds abilities by role; profiles as data; auto style");

        var kits = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, enemies.Sniper, enemies.Assassin, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Brutebeast, gunner, brawler };
        var units = kits.Select((k, i) => U(k, "u" + i, Team.Enemy, 0, 0)).ToList();

        // --- The role lookups find exactly what the old name and shape lookups found, on every kit.
        {
            var mismatches = new List<string>();
            void Same(Unit u, string what, ActionDefinition before, ActionDefinition after) { if (before != after) mismatches.Add(u.DisplayName + " " + what + ": " + (before != null ? before.Id : "none") + " vs " + (after != null ? after.Id : "none")); }
            foreach (var u in units)
            {
                Same(u, "dash", OldFind(u, "dash"), AbilityRoles.Find(u, AbilityRole.Dash));
                Same(u, "block", OldFind(u, "block"), AbilityRoles.Find(u, AbilityRole.Guard));
                Same(u, "melee strike", u.Actions.Find(a => a.Targeting == TargetType.Enemy && !a.IsRanged && a.BehaviorId == "basic_attack" && a.Damage > 0f), AbilityRoles.Find(u, AbilityRole.Strike, a => !a.IsRanged));
                Same(u, "marker", u.Actions.Find(a => a.Targeting == TargetType.Enemy && a.BehaviorId != "snipe" && a.TargetStatusesOnHit.Exists(s => s.Id == StatusIds.Marked)), AbilityRoles.Find(u, AbilityRole.Mark));
                Same(u, "area blast", u.Actions.Find(a => a.Targeting == TargetType.Position && a.Shape == AreaShape.Circle && a.Damage > 0f), AbilityRoles.Find(u, AbilityRole.AreaBlast));
                Same(u, "combo", u.Actions.Find(a => a.Targeting == TargetType.Enemy && !string.IsNullOrEmpty(a.RequiredStatus) && a.Damage > 0f && !a.IsRanged), AbilityRoles.Find(u, AbilityRole.Combo));
                // Dodge buffs: the old lookup took only plain self buffs; Retaliate and Mesmerize (squad, never played by the Skirmisher
                // style) raise dodge too and now count. Every kit an enemy style plays must match.
                if (u.AIProfile != "") Same(u, "dodge buff", u.Actions.Find(a => a.Targeting == TargetType.Self && a.BehaviorId == "self_buff" && a.SelfStatuses.Exists(s => s.Total(StatId.Dodge, false) > 0f)), AbilityRoles.Find(u, AbilityRole.DodgeBuff));
            }
            // The styles' own lookups, on the kits that play them.
            var sn = units[4]; var asn = units[5]; var sk = units[6]; var he = units[7]; var bb = units[9];
            Same(sn, "snipe", OldFind(sn, "snipe"), AbilityRoles.Find(sn, AbilityRole.Snipe));
            Same(asn, "blink (escape)", OldFind(asn, "blink"), AbilityRoles.Find(asn, AbilityRole.Escape));
            Same(asn, "blink (close in)", OldFind(asn, "blink"), AbilityRoles.Find(asn, AbilityRole.Gapcloser));
            Same(asn, "hidden strike", OldFind(asn, "phantom_strike"), AbilityRoles.Find(asn, AbilityRole.Opener));
            Same(sk, "flowing death", OldFind(sk, "flowing_death"), AbilityRoles.Find(sk, AbilityRole.Chain));
            Same(he, "repel", OldFind(he, "repel"), AbilityRoles.Find(he, AbilityRole.Peel));
            Same(he, "deluge", OldFind(he, "charged_heal"), AbilityRoles.Find(he, AbilityRole.Heal, a => a.IsCharge));
            Same(bb, "charge", OldFind(bb, "charge"), AbilityRoles.Find(bb, AbilityRole.Rush));
            Check(AbilityRoles.Find(units[0], AbilityRole.DodgeBuff).Id == "retaliate" && AbilityRoles.Find(units[1], AbilityRole.DodgeBuff).Id == "mesmerize", "Roles: Retaliate and Mesmerize now read as dodge buffs (they raise dodge)");
            Check(mismatches.Count == 0, "Roles: every AI lookup finds the same ability as before on all " + units.Count + " kits" + (mismatches.Count > 0 ? ": " + string.Join("; ", mismatches) : ""));
        }

        // --- An ability's own Roles replace the derived ones.
        {
            var custom = Fake.Make<ActionDefinition>();
            custom.Id = "custom"; custom.BehaviorId = "basic_attack"; custom.Damage = 5f; custom.Roles = AbilityRole.Peel;
            Check(AbilityRoles.Of(custom) == AbilityRole.Peel, "Roles: set on the ability, they replace the derived Strike");
        }

        // --- "auto" picks each enemy type's own style from its kit, and a sensible one for a new kit.
        {
            var expect = new Dictionary<UnitDefinition, string> { { enemies.Sniper, "sniper" }, { enemies.Assassin, "assassin" }, { enemies.Skirmisher, "skirmisher" }, { enemies.Healer, "healer" }, { enemies.Caster, "caster" }, { enemies.Brutebeast, "brutebeast" } };
            var wrong = expect.Where(kv => UnitAIs.StyleFor(U(kv.Key, "x", Team.Enemy, 0, 0)) != kv.Value).Select(kv => kv.Key.DisplayName + " -> " + UnitAIs.StyleFor(U(kv.Key, "x", Team.Enemy, 0, 0))).ToList();
            // A made-up enemy: a blink and a plain melee strike, nothing else.
            var stalker = Fake.Make<UnitDefinition>(); stalker.DisplayName = "Stalker";
            stalker.Actions.Add(enemies.Assassin.Actions.First(a => a.BehaviorId == "blink")); stalker.BasicAttack = enemies.Assassin.BasicAttack;
            var mender = Fake.Make<UnitDefinition>(); mender.DisplayName = "Mender";
            mender.Actions.Add(enemies.Healer.Actions.First(a => a.BehaviorId == "charged_heal")); mender.BasicAttack = enemies.Caster.BasicAttack;
            string s1 = UnitAIs.StyleFor(U(stalker, "s", Team.Enemy, 0, 0)), s2 = UnitAIs.StyleFor(U(mender, "m", Team.Enemy, 0, 0)), s3 = UnitAIs.StyleFor(U(gunner, "g", Team.Enemy, 0, 0));
            Check(wrong.Count == 0 && s1 == "assassin" && s2 == "healer" && s3 == "",
                "Auto style: each enemy type gets its own style back; a blink + melee kit plays the assassin, a charged heal the healer, a plain shooter the basic AI" + (wrong.Count > 0 ? " (" + string.Join(", ", wrong) + ")" : ""));
        }

        // --- An AI profile asset: its style, with its numbers on its own instance (the shared one keeps the defaults).
        {
            var profile = Fake.Make<AIProfileDefinition>();
            profile.Style = "sniper"; profile.Tuning = new List<BattleTuning.Entry>();
            profile.Set("KeepDistance", 20f); profile.Set("HighStrain", 0.9f); profile.Set("NoSuchNumber", 3f);
            var def = Fake.Make<UnitDefinition>(); def.DisplayName = "Tuned"; def.Actions.AddRange(enemies.Sniper.Actions); def.BasicAttack = enemies.Sniper.BasicAttack; def.AI = profile;
            var router = new AIRouter();
            var ai = router.For(U(def, "t", Team.Enemy, 0, 0)) as SniperAI;
            var plain = router.For(U(enemies.Sniper, "p", Team.Enemy, 0, 0)) as SniperAI;
            Check(ai != null && ai.KeepDistance == 20f && Math.Abs(ai.HighStrain - 0.9f) < 1e-6f && plain != null && plain != ai && plain.KeepDistance == 9f,
                "AI profiles: a sniper profile keeps 20m from brawlers and rests at 90% strain; the plain Sniper keeps its 9m");
            profile.Style = UnitAIs.Auto;
            var autoAi = new AIRouter().For(U(def, "t2", Team.Enemy, 0, 0)) as SniperAI;
            Check(autoAi != null && autoAi.KeepDistance == 20f, "AI profiles: an auto profile picks the sniper for a sniper kit, with its numbers");
        }

        // --- Battles with every enemy on "auto" play out exactly like their hand-given styles.
        {
            int same = 0, total = 6;
            for (int seed = 0; seed < total; seed++)
            {
                var outcomes = new List<string>();
                foreach (bool auto in new[] { false, true })
                {
                    var st = new BattleState();
                    st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                    st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                    st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                    var pool = new[] { enemies.Sniper, enemies.Healer, enemies.Assassin, enemies.Skirmisher, enemies.Caster, enemies.Brutebeast };
                    for (int i = 0; i < 4; i++)
                    {
                        var e = U(pool[(seed + i) % pool.Length], "E" + i, Team.Enemy, -4 + i * 3, 9 + (i % 2) * 3);
                        if (auto) e.AIProfile = UnitAIs.Auto;
                        st.Units.Add(e);
                    }
                    var sim = new BattleSimulation(st, 5100 + seed, null, new BoxedPaths());
                    var players = new AIRouter();
                    Run(sim, u => players.Decide(sim, u), 3000);
                    outcomes.Add(sim.Outcome + "@" + sim.Now.ToString("0.00") + "/" + sim.Timeline.Events.Count);
                }
                if (outcomes[0] == outcomes[1]) same++;
            }
            Check(same == total, "Auto style: " + same + " of " + total + " battles identical with every enemy on auto");
        }
    }
}
