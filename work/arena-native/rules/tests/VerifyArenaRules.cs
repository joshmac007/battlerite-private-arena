using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Record = System.Collections.Generic.Dictionary<string, object>;

static class VerifyArenaRules
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Throws(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Expected an argument error.");
    }

    static void VerifyRetail(string game)
    {
        string managed = Path.Combine(game, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
        {
            string dependency = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(dependency) ? Assembly.LoadFrom(dependency) : null;
        };
        var decoder = Assembly.LoadFrom(Path.Combine(managed, "MergedShared.dll"))
            .GetType("StunShared.SJSONBinary").GetMethod("Decode");
        Record root;
        using (var reader = new BinaryReader(File.OpenRead(Path.Combine(game, @"Battlerite\Gameplay.go.bin"))))
            root = (Record)decoder.Invoke(null, new object[] { reader });
        var objects = ((List<object>)root["GameObjects"]).Cast<Record>().ToLookup(x => x["Id"].ToString());
        Func<string, string, string> value = (id, key) =>
            ((List<object>)objects[id].Single()["Constants"]).Cast<Record>()
                .Single(x => x["Name"].Equals(key))["Value"].ToString();
        Action<string, string, float> equal = (id, key, expected) =>
            Require(float.Parse(value(id, key), CultureInfo.InvariantCulture) == expected,
                "Retail value mismatch for " + id + "." + key);
        equal("43546204", "IntroDuration", ArenaRules.ElevatorSeconds);
        equal("1274247864", "PhaseTime", ArenaRules.PickTemplateSeconds);
        equal("1439488599", "PreRoundDuration", ArenaRules.PreRoundSeconds);
        equal("1597037275", "TimeBeforeRoundEnd", ArenaRules.RoundEndSeconds);
        equal("1607548978", "TotalPhaseDuration", ArenaRules.PostRoundSeconds);
        Require(value("1597037275", "UseSuddenDeath") == "True", "Round can enter sudden death.");
        Require(value("43546204", "RoundPhase") == "1597037275", "Opening elevator links to combat.");
        Require(value("1607548978", "BattleritePickingPhase") == "1274247864", "Intermission links to picking.");
        Require(value("1274247864", "PreRoundPhase") == "1439488599", "Picking links to pre-round.");
        Require(value("1439488599", "RoundPhase") == "1597037275", "Pre-round links to combat.");
        const string fog = "1124727148", debuff = "1279946239";
        equal(fog, "StartRadius", ArenaRules.StartRadius);
        equal(fog, "GoalRadius1", ArenaRules.FirstRadius);
        equal(fog, "GoalRadius2", ArenaRules.SecondRadius);
        equal(fog, "GoalRadius3", ArenaRules.FinalRadius);
        equal(fog, "ShrinkDuration1", ArenaRules.FirstShrinkSeconds);
        equal(fog, "TimeUntilNextWave1", ArenaRules.FirstHoldSeconds);
        equal(fog, "ShrinkDuration2", ArenaRules.SecondShrinkSeconds);
        equal(fog, "TimeUntilNextWave2", ArenaRules.SecondHoldSeconds);
        equal(fog, "ShrinkDuration3", ArenaRules.LastShrinkSeconds);
        equal(debuff, "StartDelay", ArenaRules.FirstExposureSeconds);
        equal(debuff, "TickDuration", ArenaRules.DamageIntervalSeconds);
        equal(debuff, "TickDamage", ArenaRules.DamagePerTick);
        using (var module = ModuleDefinition.ReadModule(Path.Combine(managed, "MergedUnity.dll")))
        {
            var method = module.GetType("BloodGUI_Binding.Session.PrivateLobbyManager").Methods
                .Single(x => x.Name == "GetDefaultSettings");
            var fields = method.Body.Instructions.Where(x => x.OpCode.Code == Code.Stfld)
                .Where(x => ((FieldReference)x.Operand).DeclaringType.Name == "GameLobbySettingData")
                .Where(x => new[] { "RoundTime", "WinScore", "SuddenDeathEnabled" }.Contains(((FieldReference)x.Operand).Name))
                .ToDictionary(x => ((FieldReference)x.Operand).Name, x => x.Previous);
            Require(fields["RoundTime"].OpCode.Code == Code.Ldc_I4_S &&
                    Convert.ToInt32(fields["RoundTime"].Operand) == ArenaRules.RoundSeconds, "Default round clock.");
            Require(fields["WinScore"].OpCode.Code == Code.Ldc_I4_3 && ArenaRules.WinsRequired == 3, "Default victory target.");
            Require(fields["SuddenDeathEnabled"].OpCode.Code == Code.Ldc_I4_1, "Default vortex enabled.");
        }
        Require(File.ReadAllText(Path.Combine(game, @"Battlerite\Localization\English.ini"))
                .Contains("First team to win three rounds is victorious."), "Default win condition in localization.");
        Console.WriteLine("PASS retail private lobby defaults, phase links and timers, vortex geometry and damage.");
    }

    sealed class World : IArenaRoundWorld
    {
        public readonly int[] Health;
        public readonly float[] Distances;
        public readonly List<int> HitSeats = new List<int>();
        public int Resets;
        public World(int count) { Health = new int[count]; Distances = new float[count]; }
        public void ResetRound(int round)
        {
            Require(++Resets == round, "Each round resets once.");
            for (int i = 0; i < Health.Length; ++i) { Health[i] = 190; Distances[i] = 0; }
            HitSeats.Clear();
        }
        public bool IsAlive(int seat) { return Health[seat] > 0; }
        public float DistanceSquaredFromVortexCenter(int seat) { return Distances[seat]; }
        public void ApplyVortexDamage(int seat, int amount) { Health[seat] -= amount; HitSeats.Add(seat); }
    }

    static void Until(ArenaMatch match, int tick, Action<int> combat)
    {
        for (int i = match.LastTick + 1; i <= tick; ++i) match.Advance(i, combat);
    }

    static void VerifySeries(int[] teams)
    {
        int start = 47;
        var world = new World(teams.Length);
        var match = new ArenaMatch(teams, start, world);
        int calls = 0;
        Action<int> count = tick => calls++;
        Until(match, start + 299, count);
        Require(match.Phase == ArenaMatchPhase.Elevator && calls == 0, "Opening combat gate.");
        match.Advance(start + 299, count);
        Throws(() => match.Advance(start + 301, count));
        int[] winningTeams = { 0, 2, 1, 2, 1, 2 };
        int[] score = new int[3];
        for (int round = 0; round < winningTeams.Length; ++round)
        {
            int winner = winningTeams[round];
            int begin = match.LastTick + 1;
            match.Advance(begin, count);
            Require(match.Phase == ArenaMatchPhase.Fighting && match.TicksRemaining == 2700, "Round starts on correct tick.");
            Require(world.Health.All(h => h == 190), "All seats restored between rounds.");
            int[] losingSeats = Enumerable.Range(0, teams.Length).Where(i => teams[i] != winner).ToArray();
            // 1v1: one death is a wipe, so the partial-death step only applies to team sizes 2 and 3.
            match.Advance(begin + 1, tick => { if (teams.Length > 2) world.Health[losingSeats[0]] = 0; });
            Require(match.Phase == ArenaMatchPhase.Fighting, "One death is insufficient to end a team round.");
            int wipe = begin + 2;
            match.Advance(wipe, tick => { foreach (int i in losingSeats) world.Health[i] = 0; });
            score[winner]++;
            var result = match.Results[round];
            Require(match.Phase == ArenaMatchPhase.RoundEnding && result.Round == round + 1 &&
                    result.WinningTeam == winner && result.CombatStartTick == begin && result.WipeTick == wipe &&
                    match.Team1Score == score[1] && match.Team2Score == score[2], "Atomic wipe/scoring and recorded duration.");
            int previousCalls = calls;
            Until(match, wipe + 30, count);
            Require(match.Phase == ArenaMatchPhase.PostRound && world.Resets == round + 1, "One-second round-end gate.");
            Until(match, wipe + 360, count);
            if (round == winningTeams.Length - 1)
            {
                Require(match.MatchWinner == 2 && match.Team1Score == 2 && match.Team2Score == 3 &&
                        match.Phase == ArenaMatchPhase.Finished, "Final winner.");
                Until(match, wipe + 900, count);
                Require(world.Resets == 6 && match.Results.Count == 6 && calls == previousCalls, "Terminal result persists.");
                break;
            }
            Require(match.Phase == ArenaMatchPhase.Picking && match.Round == round + 2, "Next round after 11s post-round.");
            Until(match, wipe + 960, count);
            Require(match.Phase == ArenaMatchPhase.PreRound, "Twenty-second private pick stage.");
            Until(match, wipe + 1199, count);
            Require(calls == previousCalls && match.TicksRemaining == 1, "Countdown prevents gameplay.");
        }
        Console.WriteLine("PASS " + teams.Length / 2 + "v" + teams.Length / 2 +
            " scoreless draw, partial/wipe detection, 2-3 finish, respawns, phase deadlines, terminal result and duplicate/skipped tick handling.");
    }

    static void VerifyVortex()
    {
        int[] ages = { 0, 375, 750, 1350, 1545, 1740, 2340, 2535, 2730, 5000 };
        float[] radii = { 38, 23, 8, 8, 6.5f, 5, 5, 2.5f, 0, 0 };
        for (int i = 0; i < ages.Length; ++i)
            Require(Math.Abs(ArenaRules.RadiusAt(ages[i]) - radii[i]) < .001f, "Vortex radius at " + ages[i]);
        var w = new World(4);
        var m = new ArenaMatch(new[] { 1, 2, 2, 1 }, 0, w);
        const int onset = 3000;
        Until(m, onset - 1, null);
        Require(m.Phase == ArenaMatchPhase.Fighting && m.TicksRemaining == 1, "90s before sudden death.");
        m.Advance(onset, tick => { w.Distances[0] = 38 * 38; w.Distances[1] = 39 * 39; });
        Require(m.Phase == ArenaMatchPhase.SuddenDeath && m.VortexRadius == 38, "Vortex start radius.");
        Until(m, onset + 29, null);
        Require(w.HitSeats.Count == 0, "Initial exposure grace.");
        m.Advance(onset + 30, null);
        Require(w.HitSeats.SequenceEqual(new[] { 1 }), "Boundary was safe at radius 38.");
        m.Advance(onset + 31, null);
        Require(w.Health[0] == 175 && w.Health[1] == 175, "Threshold crossed with independent exposure clocks.");
        m.Advance(onset + 32, tick => w.Distances[0] = 0);
        Until(m, onset + 59, null);
        m.Advance(onset + 60, tick => w.Distances[0] = 10000);
        Until(m, onset + 89, null);
        Require(w.Health[0] == 175 && w.Health[1] == 160, "Safe re-entry cancels old exposure.");
        m.Advance(onset + 90, null);
        Require(w.Health[0] == 160 && w.Health[1] == 145, "Fresh one-second exposure and recurring damage.");
        m.Advance(onset + 91, tick => { w.Distances[0] = 0; w.Distances[1] = 0; });
        Until(m, onset + 2730, null);
        Require(m.VortexRadius == 0 && m.Phase == ArenaMatchPhase.SuddenDeath, "Final radius includes exact center.");
        m.Advance(onset + 2731, tick => { for (int i = 0; i < 4; ++i) w.Health[i] = 15; });
        Until(m, onset + 2760, null);
        Require(w.Health.All(h => h == 0) && m.Results.Single().WinningTeam == 0, "Simultaneous vortex deaths yield draw.");
        Console.WriteLine("PASS timed vortex shrink/holds, entry/exit/exposure, periodic damage, exact center and simultaneous wipe.");
    }

    static void Main(string[] args)
    {
        VerifyRetail(args[0]);
        Throws(() => new ArenaMatch(new[] { 1, 1, 1, 2 }, 0, new World(4)));
        Throws(() => new ArenaMatch(new[] { 1, 2, 1 }, 0, new World(3)));
        Throws(() => new ArenaMatch(new[] { 1, 1 }, 0, new World(2)));
        VerifySeries(new[] { 1, 2 });
        VerifySeries(new[] { 2, 1, 1, 2 });
        VerifySeries(new[] { 1, 2, 1, 2, 1, 2 });
        VerifyVortex();
        VerifyArenaHud.Run(args[0]);
    }
}
