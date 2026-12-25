using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public static class AutoCheckMain
{
    [STAThread] public static int Main(string[] args)
    {
        try {
            var domain=AppDomain.CreateDomain("AutoChecks",null,new AppDomainSetup { ApplicationBase=args[0] });
            try {
                var runner=(AutoCheckRunner)domain.CreateInstanceFromAndUnwrap(Assembly.GetExecutingAssembly().Location,typeof(AutoCheckRunner).FullName);
                runner.Run(args[0],args[1]);
            } finally {AppDomain.Unload(domain);}
            return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}

public sealed class AutoCheckRunner : MarshalByRefObject
{
    static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    string root,scratch;
    static void Need(bool value,string message) {if(!value)throw new Exception(message);}
    static void Wait(Task task)
    {
        var deadline=DateTime.UtcNow.AddSeconds(15);
        while(!task.IsCompleted) {Application.DoEvents();Thread.Sleep(2);if(DateTime.UtcNow>deadline)throw new Exception("Test timeout");}
        task.GetAwaiter().GetResult();Application.DoEvents();
    }
    static T Field<T>(object source,string name) {return (T)source.GetType().GetField(name,Private).GetValue(source);}
    static object Call(object source,string name,params object[] args) {return source.GetType().GetMethod(name,Private).Invoke(source,args);}
    public void Run(string root,string scratch)
    {
        this.root=root;this.scratch=scratch;Directory.CreateDirectory(scratch);
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Acceptance();GameProcessFilters();CustomGameProfiles();Backend();LiveGame();WarpCleanup();OwnedProcesses();Subprocess();UdpChecks.Run(scratch);SpaceMarineChecks.Run(root,scratch);Ui();
        Console.WriteLine("AUTOSELECT: SCOPE, RESPONSE VALIDATION, ISOLATED PLANS, PROGRESS, FAILURE, CANCELLATION, CLEANUP, UI, APPLY AND PERSISTENCE OK; NO EXTERNAL NETWORK/FILTER/TUNNEL");
    }
    void LiveGame()
    {
        var state = new DarktideLiveState();
        var hubSearch = "[PartyImmateriumHubSessionBoot] Searching for WAN lobby on ";
        var hubJoin = "[PartyImmateriumHubSessionBoot] Joined lobby fixture";
        var hubLoad = "[MechanismHub] Loading hub level fixture";
        var missionSearch = "[PartyImmateriumMissionSessionBoot] Searching for WAN lobby on ";
        var missionJoin = "[PartyImmateriumMissionSessionBoot] Joined lobby fixture";
        var running = "[ConstantElementLoading] State changed GameplayStateInit -> GameplayStateRun";
        Action<string> log = value => state.Accept("12:34:56.789 [Lua] INFO " + value);
        log("[StateTitle] Changing state account_signin -> signing_in");
        state.Accept("12:35:26.789 error:   [Backend] Failed to inflate gzip stream: 0 (null)");
        Need(state.Error == null && state.Stage == DarktideStage.SigningIn, "A recoverable response error must not end login");
        log("[StateTitle] Changing state signing_in -> loading_packages");
        log("[ConstantElementLoading] State changed StateTitle -> StateMainMenu");
        Need(state.Stage == DarktideStage.Menu, "A login that recovers after gzip errors must pass");
        state = new DarktideLiveState();
        log("[StateTitle] Changing state account_signin -> signing_in");
        state.Accept("12:35:26.789 error:   [Backend] Failed to inflate gzip stream: 0 (null)");
        log("[StateTitle] Changing state signing_in -> error");
        Need(state.Error != null && state.Stage == DarktideStage.Waiting, "First explicit login failure must advance");
        state = new DarktideLiveState();
        log("[ConstantElementLoading] State changed StateTitle -> StateMainMenu");
        Need(state.Stage == DarktideStage.Waiting, "An existing login must not count for a new strategy");
        log("[StateTitle] Changing state account_signin -> signing_in");
        log("[ConstantElementLoading] State changed StateTitle -> StateMainMenu");
        Need(state.Stage == DarktideStage.Menu, "Verified login must not require entering a hub");
        log(hubJoin); log(hubLoad); log(running);
        Need(!state.HubEntered, "Existing lobby cannot satisfy a new attempt");
        log(hubSearch); log(hubJoin); log(hubLoad);
        Need(!state.HubEntered, "Hub lobby alone is not gameplay");
        log(running);
        Need(state.HubEntered && !state.MatchEntered, "Hub must be confirmed separately from a match");
        log(missionSearch); log(missionJoin);
        log("[MechanismLeftSession] Entered with reason pong_timeout");
        log(running);
        Need(!state.MatchEntered && state.Error != null, "A single mission timeout must advance");
        state = new DarktideLiveState();
        log(missionSearch); log(missionJoin); log(running);
        Need(!state.MatchEntered, "Mission alone cannot prove the whole path");
        log(hubSearch); log(hubJoin); log(hubLoad); log(running);
        Need(!state.HubEntered, "A hub without a fresh menu cannot be credited");
        Action login = () => {
            log("[StateTitle] Changing state account_signin -> signing_in");
            log("[ConstantElementLoading] State changed StateTitle -> StateMainMenu");
        };
        Action hubFailure = () => {
            log("[ConstantElementLoading] State changed StateMainMenu -> StateLoading");
            log("[MechanismLeftSession] Entered with reason hot_join_party_hub_failed");
            log("[ConstantElementLoading] State changed StateLoading -> StateExitToMainMenu");
            log("[ConstantElementLoading] State changed StateExitToMainMenu -> StateMainMenu");
        };
        login(); hubFailure();
        Need(state.Error != null && !state.MatchEntered, "First pre-WAN hub failure missed");
        state = new DarktideLiveState();
        login(); log(hubSearch); log(hubJoin); log(hubLoad); log(running);
        Need(state.HubEntered && !state.MatchEntered && state.TimeoutMessage.Contains("матч"), "Hub cannot count as a match");
        login(); log(missionSearch); log(missionJoin); log(running);
        Need(!state.MatchEntered, "A second login must discard an earlier hub");
        log(hubSearch); log(hubJoin); log(hubLoad); log(running);
        log(missionSearch); log(missionJoin); log(running);
        Need(state.MatchEntered, "Full fresh sign-in, menu, hub and match path");
        state = new DarktideLiveState();
        state.ObserveMenu(true); state.ObserveMenu(true);
        Need(state.Stage==DarktideStage.Waiting, "Existing menu cannot start a fresh attempt");
        log("[StateTitle] Changing state account_signin -> signing_in");
        log("[StateTitle] Changing state signing_in -> loading_packages");
        Need(state.Stage==DarktideStage.SigningIn && state.Timeout.TotalMinutes==5, "Packages alone cannot prove menu");
        state.ObserveMenu(true); state.ObserveMenu(false); state.ObserveMenu(true);
        Need(state.Stage==DarktideStage.SigningIn, "One frame cannot prove menu");
        state.ObserveMenu(true);
        Need(state.Stage==DarktideStage.Menu && !state.MatchEntered, "Buffered menu must advance automatically");
        log(hubSearch); log(hubJoin); log(hubLoad); log(running);
        Need(!state.HubEntered, "Visual cue alone cannot unlock gameplay");
        log("[ConstantElementLoading] State changed StateTitle -> StateMainMenu");
        log(hubSearch); log(hubJoin); log(hubLoad); log(running);
        log(missionSearch); log(missionJoin); log(running);
        Need(state.MatchEntered, "Late menu line cannot block real hub and mission");
        state = new DarktideLiveState();
        log("[StateTitle] Changing state account_signin -> signing_in");
        state.ObserveMenu(true); state.ObserveMenu(true);
        log("[StateTitle] Changing state signing_in -> error");
        Need(state.Stage==DarktideStage.Waiting && state.Error!=null, "Explicit login failure overrides a visual cue");
        state = new DarktideLiveState();
        log("[StateTitle] Changing state account_signin -> signing_in");
        log("[ConstantElementLoading] State changed StateMainMenu -> StateLoading");
        Need(state.Stage==DarktideStage.Menu, "Fresh exit from menu proves the menu transition");
        using (var blank = new Bitmap(160,144))
        using (var button = new Bitmap(160,144))
        {
            using (var draw = Graphics.FromImage(button))
            {
                draw.Clear(Color.FromArgb(62,84,60));
                for(int x=15; x<145; x+=12) draw.FillRectangle(Brushes.White,x,60,5,20);
            }
            Need(DarktideMenu.Matches(button,button) && !DarktideMenu.Matches(button,blank) &&
                 !DarktideMenu.Matches(blank,blank), "Both aligned button captions required");
        }
        Console.WriteLine("DARKTIDE MENU: FRESH LOGIN, BUFFERED LOG, TWO VISIBLE BUTTONS, LATE ERROR AND GAMEPLAY OK");
        var loading = "[ConstantElementLoading] State changed GameplayStateRun -> StateLoading";
        var init = "[ConstantElementLoading] State changed StateLoading -> GameplayStateInit";
        var spawn = "[LoadTimesReporter] Starting timer wait_for_spawn_timer";
        var ready = "[StateGameplay] [GameplayInitStepStateWaitForGroup][rpc_group_loaded] channel_id(7), spawn_group(0), expected_spawn_group(0), peer_id(fixture)";
        Action mission = () => {
            state = new DarktideLiveState();
            login(); log(hubSearch); log(hubJoin); log(hubLoad); log(init); log(spawn); log(ready);
            Need(!state.MatchEntered && !state.WatchMatchHud, "Hub spawn incorrectly counted as a mission");
            log(running); log(missionSearch); log(missionJoin);
            Need(!state.WatchMatchHud, "Mission lobby alone cannot unlock HUD check");
            log(loading);
        };
        mission(); log(ready);
        Need(!state.MatchEntered && state.WatchMatchHud, "Early spawn before mission initialization");
        log(init); log(spawn); log(ready.Replace("expected_spawn_group(0)", "expected_spawn_group(3)"));
        Need(!state.MatchEntered, "Different spawn groups");
        log(ready);
        Need(state.MatchEntered, "Expected mission spawn before delayed Run must count");
        mission(); state.ObserveMatchHud(true); state.ObserveMatchHud(true);
        state.ObserveMatchHud(false); state.ObserveMatchHud(true); state.ObserveMatchHud(true);
        Need(!state.MatchEntered, "Transient HUD");
        state.ObserveMatchHud(true);
        Need(state.MatchEntered, "Repeated squad HUD while game is buffering");
        foreach (var reason in new[]{"transport_error","failed_found_no_lobby","remote_disconnected","pong_timeout","buffer_overflow"})
        {
            mission(); log(init); log(spawn); log("[MechanismLeftSession] Entered with reason " + reason);
            log(ready); log(running);
            Need(state.Error!=null && !state.MatchEntered && !state.WatchMatchHud, "Terminal error ignored: "+reason);
        }
        mission(); log("[ConstantElementLoading] State changed StateLoading -> StateError");
        Need(state.Error!=null, "Connection error screen must advance the profile");
        using(var bars = new Bitmap(60,300))
        {
            using(var g = Graphics.FromImage(bars))
            using(var cyan = new SolidBrush(Color.FromArgb(108,187,196)))
            {
                for(int i=0;i<3;i++)
                {
                    g.FillRectangle(cyan,0,90+i*56,60,4);
                    g.FillRectangle(Brushes.White,0,96+i*56,60,6);
                    Need(DarktideMenu.SquadVisible(bars)==(i==2), "Three squad bar pairs required");
                }
            }
        }
        Console.WriteLine("DARKTIDE MATCH: SPAWN, SQUAD HUD, FIRST FAILURE AND NO LATE PASS OK");
        var now = new DateTime(2026, 1, 2, 0, 0, 10, DateTimeKind.Utc);
        Need(DarktideLogTail.Fresh("23:59:59.123 x", now.AddSeconds(-15), now) &&
             !DarktideLogTail.Fresh("23:59:30.456 x", now.AddSeconds(-15), now), "Stale events near midnight");
        var network = new GameNetwork(true, new[]{"vpn","lan"});
        Need(network.Same(new GameNetwork(true, new[]{"lan","vpn"})) &&
             !network.Same(new GameNetwork(false, new[]{"lan","vpn"})) &&
             !network.Same(new GameNetwork(true, new[]{"other","vpn"})), "Game network isolation");

        Console.WriteLine("LIVE GAME: FULL PATH, PARTIAL RESULTS, PRE-WAN FAILURE, NETWORK AND EVENT FRESHNESS OK");
        var path = Path.Combine(scratch, "live-log-tail.txt");
        File.WriteAllText(path, "12:34:56.789 [Lua] INFO [StateTitle] Changing state account_signin -> signing_in\n");
        state = new DarktideLiveState();
        using (var tail = new DarktideLogTail(path, new FileInfo(path).Length))
        {
            tail.Read(state);
            Need(state.Stage == DarktideStage.Waiting, "Historical login must be ignored by the log cursor");
            File.AppendAllText(path, "12:35:56.789 [Lua] INFO [StateTitle] Changing state account_signin");
            tail.Read(state);
            Need(state.Stage == DarktideStage.Waiting, "A partial log row must not be interpreted");
            File.AppendAllText(path, " -> signing_in\n");
            tail.Read(state);
            Need(state.Stage == DarktideStage.SigningIn, "The cursor must retain partial rows across reads");
        }

        var candidates = new[] { Candidate("DT01"), Candidate("DT02"), Candidate("DT03") };
        foreach (var candidate in candidates) candidate.LiveGame = true;
        var session = new FakeSession();
        var live = new FakeLiveGame();
        var selector = new AutoSelector(session, new UnavailableProbe(), live);
        var progress = new InlineProgress();
        Wait(selector.Run(candidates, progress, CancellationToken.None));
        Need(candidates.All(candidate => candidate.UdpProbe == GameUdpProbe.None), "Live checks must use the real game process scope");
        Need(live.Begun == 2 && live.Tested == 2 && session.Starts == 2 && session.Stops == 3 &&
            selector.Results.Count == 2 && !selector.Results[0].Passed && selector.Results[1].Passed &&
            selector.Baselines.Count == 0 && progress.Values.Last().Percent == 100,
            "Live checks must advance on failure and finish after the first verified candidate");
        Need(candidates[1].PreviousFailure.Contains("DT01"), "DT02 must show why DT01 was stopped");
        session = new FakeSession();
        selector = new AutoSelector(session, new FakeProbe(), new FakeLiveGame { Timeout=true });
        Wait(selector.Run(candidates, null, CancellationToken.None));
        Need(session.Starts==1 && session.Stops==2 && !selector.Results.Single().Passed, "No evidence cannot pass or consume all profiles");
        session = new FakeSession();
        var sm = new AutoCandidate { Group=AutoGroup.SpaceMarine2, Code="SM01", LiveGame=true };
        selector = new AutoSelector(session, new FakeProbe(), new FakeLiveGame { Refresh=true });
        Wait(selector.Run(new[]{sm}, null, CancellationToken.None));
        Need(session.Starts==2 && session.Stops==3 && selector.Results.Single().Passed, "Refresh SM2 scope once, same candidate");
        session = new FakeSession { FailVerify=true };
        selector = new AutoSelector(session, new FakeProbe(), new FakeLiveGame());
        Wait(selector.Run(candidates, null, CancellationToken.None));
        Need(session.Starts==1 && session.Stops==2 && !selector.Results.Single().Passed, "Filter failure must stop game group");
    }
    void CustomGameProfiles()
    {
        var a = new CustomGame("A", @"C:\Games\Game Alpha.exe", "443, 27015-27020,27018-27025", "27015", true);
        var b = new CustomGame("B", "Beta.exe", "", "27015", true);
        var off = new CustomGame("Off", "Disabled.exe", "1234", "", false);
        Need(a.Executable == "Game Alpha.exe" && a.Tcp == "443,27015-27025", "Custom game normalization");
        Need(CustomGame.Parse(a.Serialize().Substring("Game=".Length)).Serialize() == a.Serialize(), "Profile round trip");
        var game = new StrategySelection<Strategy>(Strategy.None);
        var warp = new StrategySelection<WarpStrategy>(WarpStrategy.None);
        var service = new StrategySelection<ServiceStrategy>(ServiceStrategy.None);
        Func<CustomGame[], string> build = items => Zapret2.Arguments(Path.Combine(root, "profiles"),
            game, warp, service, service, game, customGames: items);
        Need(build(new[] { off }) == null, "Disabled game started the filter");
        var args = build(new[] { a, b, off });
        Need(args.Contains(@"--applist=""custom0:Game Alpha.exe""") && args.Contains(@"--applist=""custom1:Beta.exe""") &&
            !args.Contains("Disabled.exe"), "Game process list");
        foreach (var rule in args.Split(new[] { " --new " }, StringSplitOptions.None))
        {
            var id = rule.Contains("--name=custom0-") ? "custom0" : "custom1";
            Need(rule.Contains("--filter-applist=" + id), "Unscoped custom game rule");
        }
        Need(!build(new[] { b }).Contains("tcp.DstPort"), "UDP-only game captured TCP");
        Need(!build(new[] { new CustomGame("TCP", "Game.exe", "5000", "", true) }).Contains("udp.DstPort"),
            "TCP-only game captured UDP");
        foreach (var input in new[] { "0", "65536", "20-10", "1,,2", "1 --new" })
        {
            bool rejected = false;
            try { new CustomGame("Test", "Game.exe", input, "", true); }
            catch (ArgumentException) { rejected = true; }
            Need(rejected, "Accepted invalid port list");
        }
        Console.WriteLine("CUSTOM GAMES: PROFILE ROUND TRIP, PORT VALIDATION AND PROCESS SCOPES OK");
    }

    void GameProcessFilters()
    {
        var game=new StrategySelection<Strategy>(Strategy.Standard);
        var noGame=new StrategySelection<Strategy>(Strategy.None);
        var warp=new StrategySelection<WarpStrategy>(WarpStrategy.Standard);
        var service=new StrategySelection<ServiceStrategy>(ServiceStrategy.Standard);
        var scope=Path.Combine(scratch,"process-scope.txt");File.WriteAllText(scope,"1.1.1.1\n");
        Func<GameUdpProbe,string> build=probe=>Zapret2.Arguments(Path.Combine(root,"profiles"),game,warp,service,service,game,scope,probe);
        var normal=build(GameUdpProbe.None);
        var self=Path.GetFileName(Application.ExecutablePath);
        foreach(var probe in new[]{GameUdpProbe.None,GameUdpProbe.Darktide,GameUdpProbe.SpaceMarine2}) {
            var args=build(probe);
            Need(args.Contains("--applist=\"darktide:Darktide.exe"+(probe==GameUdpProbe.Darktide?","+self:"")+"\""),"DT probe owner isolation");
            Need(args.Contains("--applist=\"space-marine-2:Warhammer 40000 Space Marine 2 - Retail.exe"+(probe==GameUdpProbe.SpaceMarine2?","+self:"")+"\""),"SM probe owner isolation");
            var rules=args.Split(new[]{" --new "},StringSplitOptions.None);
            foreach(var name in new[]{"darktide-udp","darktide-quic","space-marine-2-udp","space-marine-2-quic","space-marine-2-echo"}) {
                var rule=rules.Single(r=>r.Contains("--name="+name+" "));
                Need(rule.Contains("--filter-applist="+(name.StartsWith("darktide-")?"darktide":"space-marine-2")),"Missing game process scope: "+name);
                Need(!rule.Contains("--filter-applist-neg"),"Unknown/foreign process must not match game rule");
            }
            foreach(var rule in rules.Where(r=>r.Contains("--name=warp-")||r.Contains("--name=discord-")||r.Contains("--name=youtube-")||r.Contains("--filter-tcp=")))
                Need(!rule.Contains("--filter-applist="),"Non-game UDP behavior changed");
        }
        Need(build(GameUdpProbe.None)==normal,"Probe authorization leaked to ordinary launch");
        bool rejected=false;
        try{Zapret2.Arguments(Path.Combine(root,"profiles"),noGame,warp,service,service,game,null,GameUdpProbe.Darktide);}catch(InvalidOperationException){rejected=true;}
        Need(rejected,"Disabled game accepted probe authorization");
        rejected=false;
        try{build((GameUdpProbe)99);}catch(ArgumentOutOfRangeException){rejected=true;}
        Need(rejected,"Invalid probe scope accepted");
        foreach(AutoGroup group in Enum.GetValues(typeof(AutoGroup))) {
            var candidate=new AutoCandidate{Group=group};
            Need(candidate.UdpProbe==(group==AutoGroup.Darktide?GameUdpProbe.Darktide:group==AutoGroup.SpaceMarine2?GameUdpProbe.SpaceMarine2:GameUdpProbe.None),"Auto-session probe routing");
        }
        Console.WriteLine("GAME UDP PROCESS FILTERS: GAME/QUIC/ECHO SCOPES, PER-GAME TEMPORARY PROBE OWNER, NORMAL-LAUNCH RESET AND SERVICE ISOLATION OK");
    }
    void Acceptance()
    {
        var ok=new CurlResponse {ExitCode=0,Status=200,Bytes=1000,ContentType="image/png",Body="warp=off\n"};
        Need(AutoProbe.Accept(AutoProbeKind.Image,ok),"Image probe");
        Need(!AutoProbe.Accept(AutoProbeKind.WarpTrace,ok),"WARP off false positive");
        ok.Body="ip=TEST\nwarp=on\n";Need(AutoProbe.Accept(AutoProbeKind.WarpTrace,ok),"WARP trace on");
        ok.Body="warp=onion\n";Need(!AutoProbe.Accept(AutoProbeKind.WarpTrace,ok),"WARP trace partial match");
        ok.Body="{\"url\":\"wss://gateway.discord.gg\"}";Need(AutoProbe.Accept(AutoProbeKind.DiscordApi,ok),"Discord API JSON");
        ok.Body="{\"url\":\"wss:\\/\\/gateway.discord.gg\"}";Need(AutoProbe.Accept(AutoProbeKind.DiscordApi,ok),"Escaped Discord API JSON");
        ok.Body="{\"url\":\"wss://gateway.discord.gg\"";Need(!AutoProbe.Accept(AutoProbeKind.DiscordApi,ok),"Malformed Discord API JSON");
        ok.Body="<html>blocked</html>";Need(!AutoProbe.Accept(AutoProbeKind.DiscordApi,ok),"HTML block page as API");
        ok.ContentType="text/html";Need(!AutoProbe.Accept(AutoProbeKind.Image,ok),"HTML block page as image");
        ok.Status=403;Need(AutoProbe.Accept(AutoProbeKind.Tls,ok)&&!AutoProbe.Accept(AutoProbeKind.Https,ok),"TLS-only scope");
        ok.Status=429;Need(!AutoProbe.Accept(AutoProbeKind.Tls,ok),"Rate limit accepted");
        ok.Status=200;ok.ExitCode=60;Need(!AutoProbe.Accept(AutoProbeKind.Tls,ok),"TLS certificate failure accepted");
        var parsed=CurlAutoHttp.Parse("hello\nBREAKWALL_PROBE:200:123:application/json\r\n",0);
        Need(parsed.Body=="hello"&&parsed.Status==200&&parsed.Bytes==123&&parsed.ContentType=="application/json","curl parser");
        Need(CurlAutoHttp.Parse("invalid",0).Status==0,"Invalid metadata accepted");
        foreach(AutoGroup group in Enum.GetValues(typeof(AutoGroup))) {
            var targets=AutoProbe.Targets(group);
            AutoProbe.ValidateTargets(Path.Combine(root,"profiles"),group,targets);
            foreach(var target in targets) {
                var command=CurlAutoHttp.Arguments(target);
                Need(command.StartsWith("-q --noproxy \"*\" ")&&!command.Contains("--insecure")&&!command.Contains("--location"),"Proxy/curlrc/cert isolation");
                Need(target.Url.Scheme=="https"&&target.Url.Port==443,"Unexpected probe transport");
            }
        }
        var rejected=false;
        try {AutoProbe.ValidateTargets(Path.Combine(root,"profiles"),AutoGroup.Darktide,new[]{new AutoProbeTarget("wrong","https://example.org/",AutoProbeKind.Tls)});}
        catch(InvalidOperationException){rejected=true;}
        Need(rejected,"Out-of-profile target accepted");
        var transport=new FakeHttp();var udp=new FakeUdp();var probe=new AutoProbe(Path.Combine(root,"profiles"),transport,udp);
        var report=probe.Test(AutoGroup.Darktide,CancellationToken.None).GetAwaiter().GetResult();
        Need(report.Passed&&transport.Count==4,"Two independent rounds");
        udp.Passed=false;Need(!probe.Test(AutoGroup.Darktide,CancellationToken.None).GetAwaiter().GetResult().Passed,"TLS without UDP accepted for Darktide");udp.Passed=true;
        transport.Fail=true;Need(!probe.Test(AutoGroup.Darktide,CancellationToken.None).GetAwaiter().GetResult().Passed,"Probe failure accepted");
    }
    static AutoCandidate Candidate(string code)
    {
        return new AutoCandidate {Group=AutoGroup.Darktide,Id="Standard",Code=code,Label=code+" test",Darktide=new StrategySelection<Strategy>(Strategy.Standard)};
    }
    void Backend()
    {
        var candidates=new[]{Candidate("DT01"),Candidate("DT02")};
        var session=new FakeSession();var selector=new AutoSelector(session,new FakeProbe());var updates=new InlineProgress();
        Wait(selector.Run(candidates,updates,CancellationToken.None));
        Need(session.Starts==2&&session.Stops==3&&session.Verifies==2&&selector.Results.All(r=>r.Passed),"Candidate lifecycle plus final cleanup");
        session=new FakeSession();selector=new AutoSelector(session,new UnavailableProbe());Wait(selector.Run(candidates,null,CancellationToken.None));
        Need(session.Starts==0&&selector.Results.All(r=>r.Skipped&&!r.Passed)&&selector.SkippedGroups.Count==1,"Missing UDP targets must skip group without filters");
        var adaptive=Candidate("DT23");adaptive.Id="Zapret2TlsCircular";
        var adaptiveProbe=new WarmingProbe();session=new FakeSession();selector=new AutoSelector(session,adaptiveProbe);
        Wait(selector.Run(new[]{adaptive},null,CancellationToken.None));
        Need(session.Starts==1&&session.Stops==2&&adaptiveProbe.Count==4&&selector.Results.Single().Passed,"Adaptive warm-up must retain one filter process");
        Need(updates.Values.Last().Percent==100&&updates.Values.Select(p=>p.Percent).SequenceEqual(updates.Values.Select(p=>p.Percent).OrderBy(x=>x)),"Progress monotonicity");
        session=new FakeSession{FailStart=true};selector=new AutoSelector(session,new FakeProbe());Wait(selector.Run(candidates,null,CancellationToken.None));
        Need(session.Stops==3&&selector.Results.All(r=>!r.Passed),"Failed starts cleanup");
        session=new FakeSession{FailVerify=true};selector=new AutoSelector(session,new FakeProbe());Wait(selector.Run(candidates,null,CancellationToken.None));
        Need(selector.Results.All(r=>!r.Passed)&&session.Stops==3,"Filter crash accepted");
        session=new FakeSession{FailStop=true};selector=new AutoSelector(session,new FakeProbe());var failed=false;
        try{Wait(selector.Run(candidates,null,CancellationToken.None));}catch(InvalidOperationException){failed=true;}
        Need(failed&&session.Starts==1&&session.Stops==2&&selector.Results.Count==0,"Cleanup failure must retry, then stop run");
        session=new FakeSession{FailFinalStop=true};selector=new AutoSelector(session,new FakeProbe());failed=false;
        try{Wait(selector.Run(candidates,null,CancellationToken.None));}catch(InvalidOperationException){failed=true;}
        Need(failed&&session.Stops==3&&selector.Results.Count==0,"Unconfirmed final cleanup must discard successes");
        session=new FakeSession();selector=new AutoSelector(session,new FakeProbe());failed=false;
        try{Wait(selector.Run(candidates,new ThrowingProgress(),CancellationToken.None));}catch(InvalidOperationException){failed=true;}
        Need(failed&&session.Stops==1,"Failure before a candidate must still run final cleanup");
        session=new FakeSession{WaitForCancel=true};selector=new AutoSelector(session,new FakeProbe());
        using(var cancellation=new CancellationTokenSource()) {
            var task=selector.Run(candidates,null,cancellation.Token);cancellation.Cancel();var cancelled=false;
            try{Wait(task);}catch(OperationCanceledException){cancelled=true;}
            Need(cancelled&&session.Starts==1&&session.Stops==2&&selector.Results.Count==0,"Cancellation plus final cleanup");
        }
        session=new FakeSession();selector=new AutoSelector(session,new FakeProbe());
        using(var cancellation=new CancellationTokenSource()) {
            session.OnFinalStop=()=>cancellation.Cancel();var cancelled=false;
            try{Wait(selector.Run(candidates,null,cancellation.Token));}catch(OperationCanceledException){cancelled=true;}
            Need(cancelled&&session.Stops==3,"Cancellation during final cleanup reported as completion");
        }
        session=new FakeSession();selector=new AutoSelector(session,new FakeProbe());
        using(var cancellation=new CancellationTokenSource()) {
            cancellation.Cancel();try{Wait(selector.Run(candidates,null,cancellation.Token));}catch(OperationCanceledException){}
            Need(session.Starts==0,"Pre-cancelled selection started filter");
        }
    }
    void WarpCleanup()
    {
        bool connected=false,disconnecting=false,failCommand=false,failStatus=false,stayConnected=false;
        int disconnects=0,polls=0;
        Func<string,CancellationToken,Task<string>> command=(argument,token)=>{
            Need(!token.IsCancellationRequested,"Cleanup used cancelled token");
            if(argument=="settings list")return Task.FromResult("Mode: Warp\n");
            if(argument=="connect"){connected=true;return Task.FromResult("");}
            if(argument=="disconnect"){
                disconnects++;disconnecting=true;
                if(failCommand)throw new InvalidOperationException("disconnect fixture");
                return Task.FromResult("");
            }
            if(argument=="--json status"){
                if(disconnecting){polls++;if(failStatus)throw new InvalidOperationException("status fixture");if(!stayConnected&&polls>=2)connected=false;}
                return Task.FromResult("{\"status\":\""+(connected?"Connected":"Disconnected")+"\"}");
            }
            throw new Exception("Unexpected WARP fixture command");
        };
        var client=new OfficialWarp(command,500);
        Wait(client.Connect(()=>false,CancellationToken.None));Wait(client.Disconnect());
        Need(!connected&&!client.OwnsConnection&&polls>=2,"Disconnect must wait for service confirmation");
        int previous=disconnects;Wait(client.Disconnect());Need(previous==disconnects,"Repeated cleanup touched unowned WARP");
        connected=true;disconnecting=false;polls=0;client=new OfficialWarp(command,500);
        Wait(client.Connect(()=>false,CancellationToken.None));Wait(client.Disconnect());
        Need(disconnects==previous&&!client.OwnsConnection&&connected,"Pre-existing WARP must remain untouched");
        connected=false;disconnecting=false;polls=0;stayConnected=true;client=new OfficialWarp(command,500);
        Wait(client.Connect(()=>false,CancellationToken.None));bool failed=false;
        try{Wait(client.Disconnect());}catch(InvalidOperationException){failed=true;}
        Need(failed&&client.OwnsConnection&&connected,"Unconfirmed disconnect must retain ownership");
        stayConnected=false;polls=0;Wait(client.Disconnect());Need(!client.OwnsConnection&&!connected,"Cleanup retry did not disconnect");
        connected=false;disconnecting=false;polls=0;failStatus=true;client=new OfficialWarp(command,500);
        Wait(client.Connect(()=>false,CancellationToken.None));failed=false;
        try{Wait(client.Disconnect());}catch(InvalidOperationException){failed=true;}
        Need(failed&&client.OwnsConnection,"Status error silently released WARP ownership");
        failStatus=false;polls=0;failCommand=true;Wait(client.Disconnect());
        Need(!client.OwnsConnection&&!connected,"Confirmed disconnection must recover from CLI failure");
        Console.WriteLine("WARP CLEANUP: DELAYED STATUS, TIMEOUT, STATUS ERROR, RETRY, CLI ERROR, IDEMPOTENCE AND PRE-EXISTING CONNECTION OK (SIMULATED CLIENT)");
    }
    void OwnedProcesses()
    {
        var engine=new Engine();var owned=Field<List<System.Diagnostics.Process>>(engine,"processes");
        var children=new List<System.Diagnostics.Process>();System.Diagnostics.Process unrelated=null,descendant=null;
        var gate=Path.Combine(scratch,"owned-process-fixture");Directory.CreateDirectory(gate);
        var locked=Path.Combine(scratch,"cleanup-locked.txt");File.WriteAllText(locked,"fixture");
        try {
            var job=Engine.CreateKillJob();typeof(Engine).GetField("job",Private).SetValue(engine,job);
            unrelated=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(scratch,"CurlFixture.exe"),"--sleep"){UseShellExecute=false,CreateNoWindow=true});
            foreach(var argument in new[]{"--spawn-child \""+gate+"\"","--sleep"}) {
                var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(scratch,"CurlFixture.exe"),argument){UseShellExecute=false,CreateNoWindow=true});
                owned.Add(child);children.Add(child);Need(Engine.AssignProcessToJobObject(job,child.Handle),"Fixture job assignment");
            }
            File.WriteAllText(Path.Combine(gate,"start"),"fixture");var deadline=DateTime.UtcNow.AddSeconds(5);
            var pidFile=Path.Combine(gate,"child.pid");while(!File.Exists(pidFile)){Thread.Sleep(10);Need(DateTime.UtcNow<deadline,"Descendant fixture timeout");}
            descendant=System.Diagnostics.Process.GetProcessById(int.Parse(File.ReadAllText(pidFile)));var ignoredHandle=descendant.Handle;
            typeof(Engine).GetField("spaceMarineScopeFile",Private).SetValue(engine,locked);
            using (var warp = new Warp())
            {
                var session = new AutoSession(engine, warp);
                using(File.Open(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
                    bool failed=false;try{Wait(session.Stop());}catch(InvalidOperationException){failed=true;}
                    Need(failed&&!engine.Running&&engine.HasOwnedResources,"A locked scope must remain retriable without retaining filter processes");
                }
                Need(owned.Count==0&&descendant.WaitForExit(2000),"Owned processes or descendants survived cleanup");
                Need(!unrelated.HasExited,"Cleanup killed unrelated process with the same executable name");
                Wait(session.Stop());Wait(session.Stop());
                Need(!engine.HasOwnedResources&&!warp.HasOwnedResources&&!File.Exists(locked),"Final cleanup did not release all owned resources");
            }
        }
        finally {
            engine.Dispose();
            foreach(var process in new[]{unrelated,descendant})if(process!=null){try{if(!process.HasExited)process.Kill();process.WaitForExit(2000);}finally{process.Dispose();}}
            foreach(var process in children)process.Dispose();
        }
        Console.WriteLine("OWNED PROCESS CLEANUP: REAL CHILDREN AND DESCENDANT EXIT; UNRELATED SAME-NAME PROCESS PRESERVED; CLEANUP ERROR AND RETRY OK (OFFLINE)");
    }
    void Subprocess()
    {
        var http=new CurlAutoHttp(Path.Combine(scratch,"CurlFixture.exe"));
        var request=http.Request(new AutoProbeTarget("fixture","https://fixture.invalid/ok",AutoProbeKind.Https),CancellationToken.None);
        Wait(request);Need(request.Result.ExitCode==0&&request.Result.Status==200&&request.Result.Body=="fixture","Real subprocess/argument parsing");
        using(var cancellation=new CancellationTokenSource()) {
            cancellation.CancelAfter(300);
            var pending=http.Request(new AutoProbeTarget("fixture","https://fixture.invalid/hang",AutoProbeKind.Tls),cancellation.Token);
            var cancelled=false;try{Wait(pending);}catch(OperationCanceledException){cancelled=true;}
            Need(cancelled,"Curl subprocess cancellation");
        }
        Thread.Sleep(50);
        foreach(var process in System.Diagnostics.Process.GetProcessesByName("CurlFixture")) {
            using(process) Need(process.HasExited,"Curl subprocess survived cancellation");
        }
    }
    void Ui()
    {
        // The cross-AppDomain runner inherits a generic synchronization context.
        // Own a dedicated STA so async UI actions use the WinForms message queue.
        Exception failure = null;
        var uiThread = new Thread(() => {
            try { RunUi(); }
            catch (Exception error) { failure = error; }
        });
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.IsBackground = true;
        uiThread.Start();
        if (!uiThread.Join(45000)) throw new Exception("UI fixture timed out");
        if (failure != null) throw new Exception("UI verification failed", failure);
    }
    void RunUi()
    {
        var preferences=Path.Combine(scratch,"preferences.txt");
        using(var window=new MainWindow(preferences,false)) {
            window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;window.Location=new Point(-32000,-32000);
            window.Show();Application.DoEvents();
            var groups=Field<Dictionary<AutoGroup,CheckBox>>(window,"autoGroups");
            var run=Field<Button>(window,"runAuto");
            Need(groups.Count==5&&groups.Values.All(option=>!option.Checked)&&!run.Enabled,"Empty selection must disable start");
            var expected=new Dictionary<AutoGroup,int>{{AutoGroup.Darktide,36},{AutoGroup.SpaceMarine2,36},{AutoGroup.Youtube,17},{AutoGroup.Discord,17},{AutoGroup.Warp,12}};
            foreach(var group in groups.Keys.ToArray()) {
                groups[group].Checked=true;Need(run.Enabled,"Checked group must enable start");
                Need(!Field<Label>(window,"autoStatus").Text.StartsWith("Отметьте"),"Selected group still asks for a checkbox");
                var plans=(List<AutoCandidate>)Call(window,"AutoCandidates");Need(plans.Count==expected[group],"Candidate count");
                foreach(var plan in plans) {
                    Need(plan.Group==group,"Unchecked group scheduled");
                    var enabled=new[]{plan.Darktide.BuiltIn!=Strategy.None,plan.SpaceMarine.BuiltIn!=Strategy.None,
                        plan.Discord.Imported!=null||plan.Discord.BuiltIn!=ServiceStrategy.None,
                        plan.Youtube.Imported!=null||plan.Youtube.BuiltIn!=ServiceStrategy.None,plan.Warp.BuiltIn!=WarpStrategy.None};
                    Need(enabled.Count(value=>value)==1,"Other group enabled in plan");
                    var method=typeof(Engine).GetMethod("Arguments",BindingFlags.Static|BindingFlags.NonPublic);
                    var args=(string)method.Invoke(null,new object[]{plan.Darktide,plan.Warp,plan.Discord,plan.Youtube,plan.SpaceMarine});
                    Need(args!=null&&args.Contains("--name="),"Candidate does not use real rule builder");
                    if(group==AutoGroup.Darktide)Need(args.Contains("--filter-udp=35500-35650,35670"),"DT ports lost");
                    if(group==AutoGroup.SpaceMarine2)Need(args.Contains("space-marine-2-udp-ip.txt")&&args.Contains("--filter-tcp=11700-11720"),"SM ports/IPs lost");
                }
                groups[group].Checked=false;
            }
            foreach(var option in groups.Values)option.Checked=true;
            Need(((List<AutoCandidate>)Call(window,"AutoCandidates")).Count==118,"Full catalog size");
            foreach(var option in groups.Values)option.Checked=false;
            groups[AutoGroup.Darktide].Checked=true;
            var picker = Field<object>(window, "darktideStrategy");
            Call(picker, "ReorderOptions", "Standard");
            Call(picker, "ToggleFavorite", 2);
            var options = Field<ListBox>(picker, "options");
            Need(options.Items[0].ToString().Contains("DT02") &&
                picker.GetType().GetProperty("Selected").GetValue(picker, null).ToString() == "Standard" &&
                File.ReadAllText(preferences).Contains("DarktideFavorites=Alternate"),
                "Favoriting should persist and reorder without choosing a strategy");
            picker.GetType().GetMethod("Restore").Invoke(picker, new object[] { "FlowExp" });
            var order = ((List<AutoCandidate>)Call(window, "AutoCandidates")).Select(plan => plan.Code).Take(5);
            Need(order.SequenceEqual(new[] { "DT01", "DT02", "DT03", "DT04", "DT05" }),
                "The selected or favorite strategy cannot hide earlier Darktide candidates");
            var saved = File.ReadAllBytes(preferences);
            var fakeSession=new FakeSession();var selector=new AutoSelector(fakeSession,new FakeProbe(),new FakeLiveGame());
            window.GetType().GetField("autoSelectorFactory",Private).SetValue(window,new Func<AutoSelector>(()=>selector));
            Call(window,"ShowPage",Field<Panel>(window,"autoPage"));
            Render(window,"autoselect-empty.png");
            Wait((Task)Call(window,"RunAutoSelection"));
            Need(Field<Label>(window,"autoPercent").Text=="3/3"&&Field<AutoProgressBar>(window,"autoProgress").Value==100&&fakeSession.Starts==2,"UI run/progress without a confirmation step");
            Need(saved.SequenceEqual(File.ReadAllBytes(preferences)), "Autoselect results must not be written to preferences");
            var rows=Field<FlowLayoutPanel>(window,"autoResults");Need(rows.Controls.Count==1,"Passed results missing");
            Need(Field<Button>(window,"nextGame").Visible, "Next strategy should be reachable after success");
            Render(window,"autoselect-success.png");
            var previous=Field<object>(window,"spaceMarineStrategy").GetType().GetProperty("Selected").GetValue(Field<object>(window,"spaceMarineStrategy"),null).ToString();
            var chosen=selector.Results.Single(result=>result.Passed).Candidate;
            var buttons=Field<List<Button>>(window,"autoApplyButtons");buttons[0].PerformClick();
            Need(File.ReadAllText(preferences).Contains("Darktide="+chosen.Id),"Apply did not persist selected strategy");
            Need(File.ReadAllText(preferences).Contains("SpaceMarine2="+previous)&&!Field<Engine>(window,"engine").Running,"Apply changed other group or started filter");
            Need(!Field<CheckBox>(window,"useWarp").Checked,"Apply enabled tunnel");
            Render(window,"autoselect-results.png");
            var more = new FakeLiveGame();
            var nextSelector = new AutoSelector(new FakeSession(),new FakeProbe(),more);
            window.GetType().GetField("autoSelectorFactory",Private).SetValue(window,new Func<AutoSelector>(()=>nextSelector));
            Field<Button>(window,"nextGame").PerformClick(); Application.DoEvents();
            Need(more.First=="DT03","Continue must start after the previous winner");
            Need(rows.Controls.Count==2, "Continue lost the first verified result");
            groups[AutoGroup.Darktide].Checked=false; groups[AutoGroup.SpaceMarine2].Checked=true;
            var interaction=new ManualMatch();
            var testSession=new FakeSession();
            var userSelector=new AutoSelector(testSession,new FakeProbe(),interaction);
            window.GetType().GetField("autoSelectorFactory",Private).SetValue(window,new Func<AutoSelector>(()=>userSelector));
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Need(SynchronizationContext.Current is WindowsFormsSynchronizationContext, "Missing UI message queue");
            var liveRun=(Task)Call(window,"RunAutoSelection");
            Application.DoEvents();
            var confirm=Field<Button>(window,"confirmMatch");
            Need(confirm.Visible && confirm.Enabled && rows.Controls.Count==0,"Results before user match confirmation");
            Render(window,"autoselect-live.png");
            Field<Button>(window,"nextGame").PerformClick();
            var deadline=DateTime.UtcNow.AddSeconds(3);
            while(testSession.Starts<2 && DateTime.UtcNow<deadline) { Application.DoEvents(); Thread.Sleep(5); }
            Application.DoEvents();
            Need(testSession.Starts==2 && confirm.Visible && confirm.Enabled,"Skip did not advance");
            confirm.PerformClick();
            Need(interaction.Active.Confirmed, "Confirmation not delivered to active SM2 candidate");
            Need(Field<AutoCandidate>(window,"currentGame")==null, "Button click was not handled");
            Wait(liveRun);
            Console.WriteLine("SM2 MANUAL CONFIRM AND SKIP OK");
            Need(userSelector.Results.Count==2 && !userSelector.Results[0].Passed && userSelector.Results[1].Passed &&
                rows.Controls.Count==1 && testSession.Stops==3,"SM2 confirmation and cleanup");
            groups[AutoGroup.SpaceMarine2].Checked=false;groups[AutoGroup.Darktide].Checked=true;
            Call(window,"ShowPage",Field<Panel>(window,"mainPage"));Render(window,"main-with-autoselect.png");
            Call(window,"ShowPage",Field<Panel>(window,"autoPage"));
            fakeSession=new FakeSession{WaitForCancel=true};selector=new AutoSelector(fakeSession,new FakeProbe(),new FakeLiveGame());
            window.GetType().GetField("autoSelectorFactory",Private).SetValue(window,new Func<AutoSelector>(()=>selector));
            var running=(Task)Call(window,"RunAutoSelection");Application.DoEvents();
            Need(Field<Button>(window,"openAuto").Enabled,"Cannot return to running selection");
            Wait((Task)Call(window,"RunAutoSelection"));Wait(running);
            Need(fakeSession.Stops==2&&!Field<bool>(window,"busy")&&!Field<bool>(window,"autoSelecting"),"UI cancellation stuck");
            Need(rows.Controls.Count==0&&Field<AutoProgressBar>(window,"autoProgress").Value<100,"Cancelled run presented as complete");
            Need(Field<Label>(window,"autoStatus").Text.StartsWith("Подбор остановлен"),"Cancellation status overwritten");
            // Selecting a WARP result changes its dropdown only, never the
            // tunnel checkbox or any other strategy, even without a live test.
            var warpCandidate=Candidate("W04");warpCandidate.Group=AutoGroup.Warp;warpCandidate.Id="Circular";
            Call(window,"ApplyAutoCandidate",warpCandidate);
            Need(File.ReadAllText(preferences).Contains("WarpStrategy=Circular")&&!Field<CheckBox>(window,"useWarp").Checked,"WARP apply connects tunnel");
            window.Hide();
        }
        using (var restored = new MainWindow(preferences, false))
        {
            var picker = Field<object>(restored, "darktideStrategy");
            Call(picker, "ReorderOptions", "Alternate");
            Need(Field<ListBox>(picker, "options").Items[0].ToString().Contains("DT02"), "Favorites should survive restart");
            Call(picker, "ToggleFavorite", 0);
            Need(Field<ListBox>(picker, "options").Items[0].ToString().Contains("Выключено") &&
                !File.ReadAllText(preferences).Contains("DarktideFavorites=Alternate"), "Favorite removal must restore catalog order");
        }
        using(var background=new MainWindow(Path.Combine(scratch,"tray-preferences.txt"),false)) {
            background.ShowInTaskbar=false; background.StartPosition=FormStartPosition.Manual; background.Location=new Point(-32000,-32000); background.Show();
            Field<CheckBox>(background,"trayMode").Checked=true;
            Field<Dictionary<AutoGroup,CheckBox>>(background,"autoGroups")[AutoGroup.Darktide].Checked=true;
            var session=new FakeSession{WaitForCancel=true}; var selector=new AutoSelector(session,new FakeProbe(),new FakeLiveGame());
            background.GetType().GetField("autoSelectorFactory",Private).SetValue(background,new Func<AutoSelector>(()=>selector));
            var pending=(Task)Call(background,"RunAutoSelection"); background.Close(); Wait(pending); Application.DoEvents();
            Need(!background.Visible && session.Stops==2 && !Field<bool>(background,"busy"), "Closing to tray left a game test active");
        }
        using(var closing=new MainWindow(Path.Combine(scratch,"close-preferences.txt"),false)) {
            closing.ShowInTaskbar=false;closing.StartPosition=FormStartPosition.Manual;closing.Location=new Point(-32000,-32000);closing.Show();
            var groups=Field<Dictionary<AutoGroup,CheckBox>>(closing,"autoGroups");groups[AutoGroup.Darktide].Checked=true;
            var session=new FakeSession{WaitForCancel=true};var selector=new AutoSelector(session,new FakeProbe(),new FakeLiveGame());
            closing.GetType().GetField("autoSelectorFactory",Private).SetValue(closing,new Func<AutoSelector>(()=>selector));
            var pending=(Task)Call(closing,"RunAutoSelection");closing.Close();Wait(pending);Application.DoEvents();
            Need(closing.IsDisposed&&session.Stops==2,"Closing did not cancel and finish cleanup");
        }
    }
    void Render(Form window,string name)
    {
        Application.DoEvents();using(var picture=new Bitmap(window.Width,window.Height)){
            window.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size));picture.Save(Path.Combine(scratch,name));
        }
    }
    sealed class FakeSession : IAutoSession
    {
        public int Starts,Stops,Verifies;public bool FailStart,FailStop,FailFinalStop,FailVerify,WaitForCancel;
        public Action OnFinalStop;
        public Task Prepare(CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();return Task.FromResult(0);}
        public Task Start(AutoCandidate candidate,CancellationToken cancellation){Starts++;if(FailStart)throw new InvalidOperationException("start fixture");return WaitForCancel?Task.Delay(-1,cancellation):Task.FromResult(0);}
        public Task Verify(AutoCandidate candidate,CancellationToken cancellation){Verifies++;if(FailVerify)throw new InvalidOperationException("filter fixture");return Task.FromResult(0);}
        public Task Stop(){Stops++;if(Stops==3&&OnFinalStop!=null)OnFinalStop();if(FailStop||(FailFinalStop&&Stops==3))throw new InvalidOperationException("stop fixture");return Task.FromResult(0);}
    }
    sealed class ThrowingProgress : IProgress<AutoProgress>
    {
        public void Report(AutoProgress value){throw new InvalidOperationException("progress fixture");}
    }
    sealed class FakeProbe : IAutoProbe
    {
        public Task<ProbeReport> Test(AutoGroup group,CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();return Task.FromResult(new ProbeReport{Passed=true,Detail="fixture"});}
    }
    sealed class ManualMatch : ILiveGameCheck
    {
        public AutoCandidate Active;
        public void Begin(AutoCandidate candidate) { }
        public async Task<ProbeReport> Test(AutoCandidate candidate, Func<Task> verify, Action<string> report, CancellationToken token)
        {
            Active=candidate; candidate.CanConfirm=true;
            report("TLS и UDP проверены. Войдите в сетевой матч и нажмите «Я в матче».");
            var deadline=DateTime.UtcNow.AddSeconds(5);
            while(!candidate.Confirmed && !candidate.Skip && DateTime.UtcNow < deadline) await Task.Delay(10,token);
            return new ProbeReport { Passed=candidate.Confirmed, EndGroup=!candidate.Skip, Detail="Матч подтверждён игроком." };
        }
    }
    sealed class FakeLiveGame : ILiveGameCheck
    {
        public int Begun, Tested;
        public bool Refresh, Timeout;
        public string First;
        public void Begin(AutoCandidate candidate) { Begun++; }
        public async Task<ProbeReport> Test(AutoCandidate candidate, Func<Task> verify, Action<string> report, CancellationToken cancellation)
        {
            await verify();
            if (First == null) First = candidate.Code;
            if (Timeout) return new ProbeReport { EndGroup = true, Detail = "timeout" };
            if (Refresh && Tested == 0) { Tested++; return new ProbeReport { RefreshScope = true, EndGroup = true }; }
            return ++Tested == 2 ? new ProbeReport { Passed = true, Detail = "Подтверждены меню, Моунингстар и сетевой матч." } :
                new ProbeReport { Detail = "Ошибка подключения: вход в сеть." };
        }
    }
    sealed class WarmingProbe : IAutoProbe
    {
        public int Count;
        public Task<ProbeReport> Test(AutoGroup group,CancellationToken cancellation){Count++;return Task.FromResult(new ProbeReport{Passed=Count>=4,Detail="adaptive fixture"});}
    }
    sealed class FakeHttp : IAutoHttp
    {
        public int Count;public bool Fail;
        public Task<CurlResponse> Request(AutoProbeTarget target,CancellationToken cancellation){Count++;return Task.FromResult(new CurlResponse{ExitCode=Fail?60:0,Status=200,Bytes=1024,ContentType="image/png",Body="warp=on\n"});}
    }
    sealed class FakeUdp : IDarktideUdpProbe
    {
        public bool Passed=true;
        public Task<ProbeReport> Prepare(CancellationToken cancellation){return Task.FromResult(new ProbeReport{Passed=true});}
        public Task<ProbeReport> Test(CancellationToken cancellation){return Task.FromResult(new ProbeReport{Passed=Passed,Detail="synthetic UDP fixture"});}
    }
    sealed class UnavailableProbe : IAutoProbe, IAutoProbePreparation
    {
        public Task<ProbeReport> PrepareGroup(AutoGroup group,CancellationToken cancellation){return Task.FromResult(new ProbeReport{Detail="synthetic unavailable target fixture"});}
        public Task<ProbeReport> Test(AutoGroup group,CancellationToken cancellation){throw new Exception("Unavailable group must not send probes");}
    }
    sealed class InlineProgress : IProgress<AutoProgress>
    {
        public readonly List<AutoProgress> Values=new List<AutoProgress>();public void Report(AutoProgress value){Values.Add(value);}
    }
}
