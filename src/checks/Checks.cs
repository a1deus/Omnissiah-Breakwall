using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

public static class CheckMain
{
    [STAThread] public static int Main(string[] args)
    {
        try {
            var setup = new AppDomainSetup { ApplicationBase = args[0] };
            var domain = AppDomain.CreateDomain("Breakwall150Checks", null, setup);
            try {
                var runner = (CheckRunner)domain.CreateInstanceFromAndUnwrap(Assembly.GetExecutingAssembly().Location, typeof(CheckRunner).FullName);
                runner.Run(args);
            } finally { AppDomain.Unload(domain); }
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

public sealed class CheckRunner : MarshalByRefObject
{
    Assembly app;
    Type engine, game, service, warp, selection;
    string root, scratch;
    static readonly BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    static readonly BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly string[] games = {
        "None","Standard","Alternate","FlowAlt2","FlowAlt3","FlowExp","FlowSimpleAlt2","Combined","FlowAlt12","CommunityAlt10",
        "ActiveGameShortTen","ActiveGameMediumFourteen","ActiveGameMediumTen","ActiveGameSix","ActiveGameEight","ActiveGameFour",
        "Zapret2Exp","Zapret2DoubleFake","DbankShort","ActiveGameMinimal","TlsSmallOverlap","TlsMd5Disorder","Zapret2TlsClone","Zapret2TlsCircular",
        "FlowsealLongTen","FlowsealLongFourteen","FlowsealDualFour","HellcatTrueconfShort","HellcatTrueconfMedium","HellcatTrueconfDual",
        "UdpNextDbank","UdpNextDbankV2","UdpNextSteam","UdpDualDbankV2","UdpDbankRefresh","UdpTrueconfRefresh","UdpDbankWindow"
    };
    readonly string[] discord = { "None","Standard","BadSequence","TimestampFake","HostSplit","TimestampOverlap","SimpleFake","SniSplit",
        "DS:ALT12","DS:ALT13","DS:EXP","AlternateTls","Zapret2DiscordExp","Zapret2DiscordCircular",
        "DS:FLOW200_ALT14","DS:FLOW200_FAKE_TLS_AUTO_ALT4","DS:FLOW200_FAKE_TLS_AUTO_ALT3","DS:FLOW200_FAKE_TLS_AUTO_ALT" };
    readonly string[] youtube = { "None","Standard","TimestampFake","HostSplit","TimestampOverlap","SimpleFake","SniSplit",
        "DS:GENERAL","DS:ALT11","DS:ALT12","DS:SIMPLE FAKE ALT2","Zapret2YoutubeCircular","Zapret2YoutubeExp",
        "DS:FLOW200_ALT14","DS:FLOW200_FAKE_TLS_AUTO_ALT4","DS:FLOW200_ALT13","DS:FLOW200_EXP","DS:FLOW200_FAKE_TLS_AUTO_ALT3" };
    readonly string[] warps = { "None","Standard","QuicBurst","MasqueTls","Circular","CircularStun","DoubleFakeSequence","DoubleFakeSteam","DoubleFakeTimestamp",
        "MasqueGooglePadding","MasqueGoogleUpgrade","MasqueRutubeUpgrade","MasqueTlsSplit" };

    public void Run(string[] args)
    {
        root = args[0]; scratch = args[2]; Directory.CreateDirectory(scratch);
        app = Assembly.LoadFrom(Path.Combine(root, "Omnissiah Breakwall.exe"));
        engine = app.GetType("Engine"); game = app.GetType("Strategy"); service = app.GetType("ServiceStrategy");
        warp = app.GetType("WarpStrategy"); selection = app.GetType("StrategySelection`1");
        if (args[1] == "config") { Configurations(); PickerMigration(); return; }
        if (args[1] == "dryrun") { DryRuns(); return; }
        if (args[1] == "updater") { UpdateChecks(args[3],args[4]); return; }
        throw new Exception("Unknown check mode");
    }
    static void Need(bool condition, string message) { if (!condition) throw new Exception(message); }
    object Pick(Type type, string name)
    {
        object value = name.StartsWith("DS:") ? app.GetType("DsStrategy").GetMethod("Get").Invoke(null,new object[]{name.Substring(3)}) : Enum.Parse(type,name);
        return Activator.CreateInstance(selection.MakeGenericType(type),new[]{value});
    }
    string Arguments(string dt, string sm, string w, string ds, string yt)
    {
        return (string)engine.GetMethod("Arguments",StaticPrivate).Invoke(null,new[]{Pick(game,dt),Pick(warp,w),Pick(service,ds),Pick(service,yt),Pick(game,sm)});
    }
    List<string[]> Cases(bool full)
    {
        var cases = new List<string[]> { new[]{"None","None","None","None","None"} };
        foreach(var g in games.Skip(1)) {
            cases.Add(new[]{g,"None","None","None","None"}); cases.Add(new[]{"None",g,"None","None","None"});
        }
        foreach(var d in discord.Skip(1)) cases.Add(new[]{"None","None","None",d,"None"});
        foreach(var y in youtube.Skip(1)) cases.Add(new[]{"None","None","None","None",y});
        foreach(var w in warps.Skip(1)) cases.Add(new[]{"None","None",w,"None","None"});
        for(var i=1;i<games.Length;i++) {
            for(var j=0;j<(full?warps.Length:1);j++)
                cases.Add(new[]{games[i],games[games.Length-i],warps[(i+j)%warps.Length],discord[i%discord.Length],youtube[i%youtube.Length]});
        }
        foreach(var w in warps) {
            cases.Add(new[]{"Zapret2TlsCircular","Zapret2TlsClone",w,"Zapret2DiscordCircular","Zapret2YoutubeCircular"});
            cases.Add(new[]{"Zapret2TlsClone","Zapret2TlsCircular",w,"DS:EXP","DS:ALT12"});
        }
        foreach(var w in warps.Skip(1))
            cases.Add(new[]{"CommunityAlt10","CommunityAlt10",w,"Standard","Standard"});
        if(full) foreach(var d in discord)foreach(var y in youtube)foreach(var w in warps)
            cases.Add(new[]{"Zapret2TlsCircular","Zapret2TlsClone",w,d,y});
        return cases;
    }
    void Configurations()
    {
        var count=0; var longest=0;
        var lua=string.Join("\n",new[]{"zapret-lib.lua","zapret-antidpi.lua","zapret-auto.lua","quic-upgrade.lua","breakwall-game.lua"}
            .Select(file=>File.ReadAllText(Path.Combine(root,"engine","zapret2",file))));
        var functions=new HashSet<string>(Regex.Matches(lua,@"\bfunction\s+(\w+)\s*\(").Cast<Match>().Select(m=>m.Groups[1].Value));
        foreach(var c in Cases(true)) {
            var a=Arguments(c[0],c[1],c[2],c[3],c[4]); count++;
            if(c.All(x=>x=="None")) { Need(a==null,"All disabled must produce no command"); continue; }
            Need(a!=null&&!a.Contains("--dpi-desync")&&!a.Contains("{")&&!a.Contains("}"),"Legacy or unresolved command");
            Need(a.Length+root.Length+128<32767,"Windows command-line limit"); longest=Math.Max(longest,a.Length);
            Need(a.Contains("--wf-tcp-in=")&&a.Contains("--wf-tcp-out="),"TCP capture lost");
            Need(a.Contains("--wf-raw=\"!impostor and !loopback")&&!a.Contains("--wf-raw-filter="),"Duplicated WinDivert constructor filter");
            Need(a.Contains("tcp.PayloadLength>0")&&a.Contains("ip.DstAddr < 10.0.0.0")&&a.Contains("ipv6.SrcAddr < fc00::0"),"Native default capture guards lost");
            Need(a.Contains("--wf-tcp-empty=0")&&!a.Contains("wssize")&&!a.Contains("--ipcache-hostname"),"Unrequested WS behavior enabled");
            Need(!a.Contains("--lua-desync=quic_upgrade")||a.Contains("/quic-upgrade.lua\""),"QUIC helper not loaded");
            foreach(Match call in Regex.Matches(a,@"--lua-desync=(\w+)"))
                Need(functions.Contains(call.Groups[1].Value),"Missing Lua function: "+call.Value);
            var loaded=new HashSet<string>(Regex.Matches(a,@"--blob=(\w+):").Cast<Match>().Select(m=>m.Groups[1].Value));
            loaded.UnionWith(new[]{"fake_default_tls","fake_default_wireguard","ch_clone"});
            foreach(Match reference in Regex.Matches(a,@"(?:blob|seqovl_pattern|pattern|fallback)=(\w+)"))
                Need(loaded.Contains(reference.Groups[1].Value),"Missing blob import: "+reference.Value);
            var rules=a.Split(new[]{" --new "},StringSplitOptions.None);
            var names=rules.Select(r=>Regex.Match(r,@"--name=(\S+)").Groups[1].Value).ToArray();
            Need(names.All(n=>n.Length>0)&&names.Distinct().Count()==names.Length,"Missing/duplicate profile name");
            Need(a.Contains("--applist=\"darktide:Darktide.exe\"")==(c[0]!="None"),"DT normal process list");
            Need(a.Contains("--applist=\"space-marine-2:Warhammer 40000 Space Marine 2 - Retail.exe\"")==(c[1]!="None"),"SM normal process list");
            foreach(var r in rules) {
                var name=Regex.Match(r,@"--name=(\S+)").Groups[1].Value;
                var gameUdp=r.Contains("--filter-udp=")&&(name.StartsWith("darktide-")||name.StartsWith("space-marine-2-"));
                if(gameUdp)Need(r.Contains("--filter-applist="+(name.StartsWith("darktide-")?"darktide":"space-marine-2")),"Game UDP missing process gate: "+name);
                else Need(!r.Contains("--filter-applist="),"Process gate leaked to another profile: "+name);
            }
            var keys=Regex.Matches(a,@"circular:key=([^:\s]+)").Cast<Match>().Select(m=>m.Groups[1].Value).ToArray();
            Need(keys.Distinct().Count()==keys.Length,"Circular counters shared across profiles");
            var extendedDt=c[0].StartsWith("Udp",StringComparison.Ordinal);
            var extendedSm=c[1].StartsWith("Udp",StringComparison.Ordinal);
            Need(a.Contains("/aws-game-ip.txt\"")==(extendedDt||extendedSm),"AWS scope leaked into old or disabled strategies");
            var periodic=c[0]=="UdpDbankRefresh"||c[0]=="UdpTrueconfRefresh"||c[1]=="UdpDbankRefresh"||c[1]=="UdpTrueconfRefresh";
            Need(a.Contains("/breakwall-game.lua\"")==periodic,"Refresh helper loaded outside periodic variants");
            if(extendedSm) {
                var udpRule=rules.First(r=>r.Contains("--name=space-marine-2-udp "));
                Need(udpRule.Contains("/aws-game-ip.txt\"")&&a.Contains("ip.DstAddr >= 13.48.0.0")&&a.Contains("ip.DstAddr <= 13.51.255.255"),"AWS added to profile without matching capture scope");
                Need(rules.First(r=>r.Contains("--name=space-marine-2-extra-tls ")).Contains("/aws-game-ip.txt\""),"New SM TLS scope differs from AWS game scope");
            }
            if(extendedDt||extendedSm) {
                var awsName=extendedDt?"darktide-aws-tls":"space-marine-2-aws-tls";
                var awsRule=rules.First(r=>r.Contains("--name="+awsName+" "));
                Need(awsRule.Contains("--filter-tcp=443 --filter-l7=tls")&&!awsRule.Contains("--filter-udp="),"AWS fallback escaped TLS443");
                if(c[4]!="None")Need(Array.IndexOf(names,awsName)>Array.FindLastIndex(names,n=>n.StartsWith("youtube-")),"AWS fallback precedes named YouTube rules");
                if(c[3]!="None")Need(awsRule.Contains("/discord.txt\""),"AWS fallback missing Discord exclusion");
                Need(!a.Contains("--filter-udp=1024-65535"),"Broad upstream game filter imported");
            }
            if(c[0]!="None") {
                var rule=rules.First(r=>r.Contains("--name=darktide-udp "));
                var refresh=c[0]=="UdpDbankRefresh"||c[0]=="UdpTrueconfRefresh";
                Need(rule.Contains("--filter-udp=35500-35650,35670")&&
                    (refresh?rule.Contains("--out-range=a --payload=all --lua-desync=game_udp_refresh:"):rule.Contains("--out-range=-n")),"DT UDP scope/cutoff");
            } else Need(!names.Any(n=>n.StartsWith("darktide-")),"Disabled DT captured by own profile");
            if(c[1]!="None") {
                var rule=rules.First(r=>r.Contains("--name=space-marine-2-udp "));
                Need(rule.Contains("space-marine-2-ip.txt")&&rule.Contains("space-marine-2-udp-ip.txt"),"SM UDP IP restriction");
                Need(rules.First(r=>r.Contains("--name=space-marine-2-extra-tls ")).Contains("--filter-l7=tls"),"SM extra protocol restriction");
                if(c[3]!="None") {
                    var voice=rules.First(r=>r.Contains("--name=discord-voice "));
                    Need(!voice.Contains("unknown")&&Array.IndexOf(names,"discord-voice")<Array.IndexOf(names,"space-marine-2-udp"),"SM/Discord overlap");
                }
            } else Need(!names.Any(n=>n.StartsWith("space-marine-2-")),"Disabled SM profile");
            if(c[2]=="None") Need(!names.Any(n=>n.StartsWith("warp-")),"Disabled WARP profile");
            else if(c[2].StartsWith("Masque",StringComparison.Ordinal)&&c[2]!="MasqueTls") {
                var masque=rules.First(r=>r.Contains("--name=warp-masque-quic "));
                Need(masque.Contains("--filter-udp=443,500,1701,4500,4443,8443,8095")&&masque.Contains("--filter-l7=quic")&&masque.Contains("warp-masque.txt"),"New WARP escaped MASQUE scope");
                var wireguard=rules.First(r=>r.Contains("--name=warp-wireguard "));
                Need(wireguard.Contains("wireguard_initiation")&&!wireguard.Contains("udplen")&&!wireguard.Contains("quic_upgrade"),"MASQUE recipe applied to WireGuard");
            }
            if(c[3]=="None") Need(!names.Any(n=>n.StartsWith("discord-")),"Disabled Discord profile");
            if(c[4]=="None") Need(!names.Any(n=>n.StartsWith("youtube-")),"Disabled YouTube profile");
            if(c[3]!="None"&&c[4]!="None")foreach(var rule in rules.Where(r=>r.Contains("--name=youtube-")))
                Need(rule.Contains("--hostlist-exclude=\"")&&rule.Contains("/discord.txt\""),"YouTube steals Discord hostname");
            if(c[4].StartsWith("DS:FLOW200_",StringComparison.Ordinal)) {
                Need(Array.IndexOf(names,"youtube-video-quic")<Array.IndexOf(names,"youtube-quic")&&Array.IndexOf(names,"youtube-video-quic")>=0,"Video QUIC profile order");
                if(c[4]=="DS:FLOW200_ALT13"||c[4]=="DS:FLOW200_EXP")
                    Need(Array.IndexOf(names,"youtube-video-tls")>=0&&Array.IndexOf(names,"youtube-video-tls")<Array.IndexOf(names,"youtube-tls"),"Video TLS profile order");
            }
        }
        foreach(var item in new[]{new[]{"Standard","-n1"},new[]{"Alternate","-n3"},new[]{"FlowAlt2","-n1"},new[]{"FlowSimpleAlt2","-n2"},
            new[]{"ActiveGameSix","-n4"},new[]{"FlowsealLongTen","-n4"},new[]{"FlowsealLongFourteen","-n3"},new[]{"FlowsealDualFour","-n4"}}) {
            var rule=Arguments(item[0],"None","None","None","None").Split(new[]{" --new "},StringSplitOptions.None).Last();
            Need(rule.Contains("--out-range="+item[1]+" "),"Packet cutoff changed: "+item[0]);
        }
        Need(Arguments("Zapret2Circular","None","None","None","None")==Arguments("ActiveGameEight","None","None","None","None"),"Merged game alias differs");
        foreach(var recipe in new[]{new[]{"HellcatTrueconfShort","12","1"},new[]{"HellcatTrueconfMedium","8","3"},new[]{"HellcatTrueconfDual","5","3"}})
            foreach(var sm in new[]{false,true}) {
                var a=Arguments(sm?"None":recipe[0],sm?recipe[0]:"None","None","None","None");
                var rule=a.Split(new[]{" --new "},StringSplitOptions.None).Last();
                Need(rule.Contains("--out-range=-n"+recipe[2]+" --payload=all")&&rule.Contains("fake:blob=quic_trueconf:repeats="+recipe[1]+":payload=all"),"Hellcat recipe/cutoff mismatch");
                Need(rule.Contains("fake:blob=quic_4pda:repeats=5:payload=all")== (recipe[0]=="HellcatTrueconfDual"),"Hellcat mixed recipe mismatch");
                Need(!rule.Contains("blob=active_game"),"Hellcat uses old shared game blob");
                var standard=Arguments(sm?"None":"Standard",sm?"Standard":"None","None","None","None");
                var web=a.Split(new[]{" --new "},StringSplitOptions.None).Skip(1).Reverse().Skip(1).Reverse();
                var standardWeb=standard.Split(new[]{" --new "},StringSplitOptions.None).Skip(1).Reverse().Skip(1).Reverse();
                Need(web.SequenceEqual(standardWeb),"Hellcat changed game web rules");
            }
        var required=(IEnumerable<string>)app.GetType("Zapret2").GetProperty("RequiredFiles",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null,null);
        Need(required.Contains(Path.Combine("engine","quic_initial_trueconf_ru.bin")),"TrueConf absent from updater dependencies");
        using(var hash=System.Security.Cryptography.SHA256.Create()) {
            var digest=BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(Path.Combine(root,"engine","quic_initial_trueconf_ru.bin")))).Replace("-","");
            Need(digest=="86FBDC33D2B733AEC6F1008319407604BA632EC353AD668C4E66396D49CDB408","TrueConf differs from verified donor");
        }
        Need(!Arguments("Standard","None","None","None","None").Contains("quic_trueconf"),"New blob imported by old strategy");
        foreach(var item in new[]{new[]{"UdpNextDbank","quic_dbank","10","4"},new[]{"UdpNextDbankV2","quic_dbank2","10","4"},
            new[]{"UdpNextSteam","quic_steam","10","4"},new[]{"UdpDualDbankV2","quic_dbank2","5","3"},new[]{"UdpDbankWindow","quic_dbank2","2","20"}}) {
            foreach(var sm in new[]{false,true}) {
                var a=Arguments(sm?"None":item[0],sm?item[0]:"None","None","None","None");
                var rule=a.Split(new[]{" --new "},StringSplitOptions.None).Last();
                Need(rule.Contains("--out-range=-n"+item[3]+" --payload=all")&&rule.Contains("fake:blob="+item[1]+":repeats="+item[2]+":payload=all"),"New UDP recipe mismatch");
                Need(rule.Contains("fake:blob=quic_4pda:")==(item[0]=="UdpDualDbankV2"),"Dual template mismatch");
            }
        }
        foreach(var item in new[]{new[]{"UdpDbankRefresh","quic_dbank2"},new[]{"UdpTrueconfRefresh","quic_trueconf"}}) {
            var a=Arguments(item[0],"None","None","None","None");
            Need(a.Contains("--out-range=a --payload=all --lua-desync=game_udp_refresh:blob="+item[1]+":repeats=2:payload=all:interval=5"),"Periodic recipe/rate changed");
        }
        Console.WriteLine("CONFIGURATIONS "+count+"; MAX ARGUMENT LENGTH "+longest);
    }
    void PickerMigration()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var main=app.GetType("MainWindow");
        var preferenceFile=Path.Combine(scratch,"empty-preferences.txt");
        using(var window=(Form)Activator.CreateInstance(main,new object[]{preferenceFile,false})) {
            foreach(var field in new[]{"darktideStrategy","spaceMarineStrategy","discordStrategy","youtubeStrategy","warpStrategy"}) {
                var picker=main.GetField(field,InstancePrivate).GetValue(window); var type=picker.GetType();
                var options=(ListBox)type.GetField("options",InstancePrivate).GetValue(picker);
                var expected=field=="darktideStrategy"||field=="spaceMarineStrategy"?37:field=="discordStrategy"?18:field=="youtubeStrategy"?18:13;
                Need(options.Items.Count==expected,"Wrong picker count: "+field);
                var ids=field=="darktideStrategy"||field=="spaceMarineStrategy"?games:field=="discordStrategy"?discord:field=="youtubeStrategy"?youtube:warps;
                foreach(var id in ids) { type.GetMethod("Restore").Invoke(picker,new object[]{id});
                    Need(type.GetProperty("Selected").GetValue(picker,null).ToString()==id,"Preference ID lost: "+id); }
                if(expected==37)foreach(var alias in new[]{"Zapret2Circular","FlowAlt7","DS:ALT5"}) {
                    type.GetMethod("Restore").Invoke(picker,new object[]{alias});
                    var actual=type.GetProperty("Selected").GetValue(picker,null).ToString();
                    Need(actual==(alias=="Zapret2Circular"?"ActiveGameEight":alias=="FlowAlt7"?"FlowAlt2":"ActiveGameMediumFourteen"),"Alias migration failed");
                }
                if(field=="discordStrategy") {
                    type.GetMethod("Restore").Invoke(picker,new object[]{"LegacyAlternateTls"});
                    Need(type.GetProperty("Selected").GetValue(picker,null).ToString()=="AlternateTls","DS11 migration");
                }
                type.GetMethod("Restore").Invoke(picker,new object[]{field=="spaceMarineStrategy"?"None":"Standard"});
            }
            // Render our own form offscreen; never load the user's preferences
            // or start a filter/tunnel. Child handles need a shown parent.
            window.ShowInTaskbar=false; window.StartPosition=FormStartPosition.Manual; window.Location=new Point(-32000,-32000);
            window.Show(); Application.DoEvents();
            using(var picture=new Bitmap(window.Width,window.Height)) { window.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size)); picture.Save(Path.Combine(scratch,"main-window.png")); }
            var page=(Panel)main.GetField("strategiesPage",InstancePrivate).GetValue(window);
            main.GetMethod("ShowPage",InstancePrivate).Invoke(window,new object[]{page}); Application.DoEvents();
            using(var picture=new Bitmap(window.Width,window.Height)) { window.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size)); picture.Save(Path.Combine(scratch,"strategies-window.png")); }
            var about=(Panel)main.GetField("aboutPage",InstancePrivate).GetValue(window);
            main.GetMethod("ShowPage",InstancePrivate).Invoke(window,new object[]{about}); Application.DoEvents();
            var authors=about.Controls.OfType<Panel>().Single(card=>card.AccessibleName=="Авторы источников");
            var links=authors.Controls.OfType<LinkLabel>().ToArray();
            Need(links.Length==5&&links.Any(link=>link.Text=="Hellcat-95")&&links.Last().Text=="Dunterbabochka"&&links.Last().Bottom<authors.Height,"Source attribution missing/clipped");
            using(var picture=new Bitmap(window.Width,window.Height)) { window.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size)); picture.Save(Path.Combine(scratch,"about-window.png")); }
            window.Hide();
        }
        Console.WriteLine("PICKERS AND PREFERENCE ALIASES OK");
    }
    void DryRuns()
    {
        var count=0;
        // Match the production launcher: executable and all runtime DLLs are
        // colocated, while lists/Lua are read from the portable project folder.
        var runtime=Path.Combine(scratch,"runtime"); Directory.CreateDirectory(runtime);
        foreach(var file in new[]{"zapret2/winws2.exe","zapret2/WinDivert.dll","cygwin1.dll","WinDivert64.sys"})
            File.Copy(Path.Combine(root,"engine",file.Replace('/',Path.DirectorySeparatorChar)),Path.Combine(runtime,Path.GetFileName(file)),true);
        var cases=Cases(false);
        foreach(var size in new[]{4,16}) {
            var scope=Path.Combine(scratch,"synthetic-echo-"+size+".txt");
            File.WriteAllLines(scope,Enumerable.Range(0,size).Select(i=>"1.1.1."+(i*2+1)).ToArray());
            cases.Add(new[]{"CommunityAlt10","CommunityAlt10","QuicBurst","Standard","Standard",scope});
            foreach(var w in warps.Skip(1))
                cases.Add(new[]{"CommunityAlt10","UdpDbankRefresh",w,"Zapret2DiscordCircular","Zapret2YoutubeCircular",scope});
        }
        foreach(var strategy in games.Skip(1)) {
            cases.Add(new[]{strategy,"None","None","None","None",null,"Darktide"});
            cases.Add(new[]{"None",strategy,"None","None","None",Path.Combine(scratch,"synthetic-echo-4.txt"),"SpaceMarine2"});
        }
        using(var compiler=new OfflineFilterCompiler(Path.Combine(runtime,"WinDivert.dll")))
        using(var log=new StreamWriter(Path.Combine(scratch,"dry-run.log"))) foreach(var c in cases) {
            var a=Arguments(c[0],c[1],c[2],c[3],c[4]); if(a==null) continue;
            if(c.Length>=6) a=(string)app.GetType("Zapret2").GetMethod("Arguments",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,new[]{(object)Path.Combine(root,"profiles"),Pick(game,c[0]),Pick(warp,c[2]),Pick(service,c[3]),Pick(service,c[4]),Pick(game,c[1]),c[5],
                    Enum.Parse(app.GetType("GameUdpProbe"),c.Length==7?c[6]:"None"),null});
            var bundle=Path.Combine(root,"engine","zapret2");
            var filterFile=Path.Combine(scratch,"filter-"+count.ToString("D3")+".txt");
            var info=new ProcessStartInfo(Path.Combine(runtime,"winws2.exe"),"--dry-run --wf-save=\""+filterFile+"\" "+a) {
                WorkingDirectory=runtime,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            info.EnvironmentVariables["PATH"]=Path.Combine(root,"engine")+";"+Environment.GetEnvironmentVariable("PATH");
            info.EnvironmentVariables["__COMPAT_LAYER"]="RunAsInvoker";
            for(var attempt=0;attempt<3;attempt++) using(var process=Process.Start(info)) {
                var stdout=process.StandardOutput.ReadToEndAsync(); var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(10000)) { process.Kill(); throw new Exception("Dry-run timeout"); }
                var text=stdout.Result+stderr.Result;
                log.WriteLine(string.Join("|",c)+" exit="+process.ExitCode); log.WriteLine(text); log.Flush();
                // A rare Windows DLL-initialization failure occurs before main,
                // without output. Retry only that exact startup failure; never
                // hide an engine/configuration/filter-compiler rejection.
                if(process.ExitCode==unchecked((int)0xc0000142)&&string.IsNullOrWhiteSpace(text)&&attempt<2) {
                    log.WriteLine("Windows native initialization retry "+(attempt+1));log.Flush();Thread.Sleep(250);continue;
                }
                Need(process.ExitCode==0,"Dry-run failed: "+string.Join("|",c)+"\n"+text);
                Need(File.Exists(filterFile),"Full WinDivert filter was not saved");
                compiler.Check(File.ReadAllText(filterFile)); count++;break;
            }
            Thread.Sleep(50);
        }
        // winws2 --dry-run verifies command-line parameters and capture filters,
        // but does not execute Lua init code. Run GameRefreshChecks.lua in a Lua
        // interpreter separately; a successful dry-run cannot prove its asserts.
        Console.WriteLine("WINWS2 DRY-RUNS AND FULL WINDIVERT FILTER COMPILATIONS "+count);
    }

    // Compile only: never call WinDivertOpen, install a driver or intercept traffic.
    sealed class OfflineFilterCompiler : IDisposable
    {
        readonly IntPtr module;
        readonly Compile compile;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)]
        [return:MarshalAs(UnmanagedType.Bool)]
        delegate bool Compile(string filter,int layer,[Out] byte[] result,uint capacity,out IntPtr error,out uint position);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")] [return:MarshalAs(UnmanagedType.Bool)] static extern bool FreeLibrary(IntPtr module);
        internal OfflineFilterCompiler(string file)
        {
            module=LoadLibraryEx(file,IntPtr.Zero,0x1100);
            Need(module!=IntPtr.Zero,"Cannot load offline WinDivert compiler: "+Marshal.GetLastWin32Error());
            try { compile=(Compile)(object)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"WinDivertHelperCompileFilter"),typeof(Compile)); }
            catch { FreeLibrary(module);throw; }
        }
        internal void Check(string filter)
        {
            IntPtr error;uint position;
            Need(compile(filter,0,null,0,out error,out position),"WinDivert filter rejected at "+position+": "+Marshal.PtrToStringAnsi(error));
        }
        public void Dispose(){FreeLibrary(module);}
    }

    void UpdateChecks(string zip, string oldAssembly)
    {
        var update=app.GetType("ReleaseUpdate");
        var payload=Path.Combine(scratch,"payload");
        update.GetMethod("ExtractPackage",StaticPrivate).Invoke(null,new object[]{zip,payload});
        Need(!File.Exists(Path.Combine(payload,"engine","winws.exe")),"Old engine shipped");
        var install=Path.Combine(scratch,"installed"); Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(install,"README.md"),"old readme");
        Directory.CreateDirectory(Path.Combine(install,"engine"));
        File.WriteAllText(Path.Combine(install,"engine","winws.exe"),"old engine fixture");
        Directory.CreateDirectory(Path.Combine(install,"profiles"));
        File.WriteAllText(Path.Combine(install,"profiles","base.args"),"old rule fixture");
        File.WriteAllText(Path.Combine(install,"profiles","user-custom.txt"),"keep custom");
        var work=Path.Combine(scratch,"transaction"); Directory.CreateDirectory(work);
        var type=update.GetNestedType("UpdateFiles",BindingFlags.NonPublic);
        var transaction=Activator.CreateInstance(type,new object[]{install,payload,work});
        type.GetMethod("Apply").Invoke(transaction,null);
        Need(!File.Exists(Path.Combine(install,"engine","winws.exe"))&&!File.Exists(Path.Combine(install,"profiles","base.args")),"Retired files not removed");
        Need(File.Exists(Path.Combine(install,"engine","zapret2","winws2.exe")),"New engine absent");
        Need(File.ReadAllText(Path.Combine(install,"profiles","user-custom.txt"))=="keep custom","User file lost");
        type.GetMethod("Rollback").Invoke(transaction,null);
        Need(File.ReadAllText(Path.Combine(install,"README.md"))=="old readme","Replacement rollback");
        Need(File.ReadAllText(Path.Combine(install,"engine","winws.exe"))=="old engine fixture","Retirement rollback");
        Need(File.ReadAllText(Path.Combine(install,"profiles","base.args"))=="old rule fixture","Profile rollback");
        Need(!File.Exists(Path.Combine(install,"engine","zapret2","winws2.exe")),"Added-file rollback");
        // Fail after a partial application, then recover only applied changes.
        var failRoot=Path.Combine(scratch,"fail-root"); var failPayload=Path.Combine(scratch,"fail-payload");
        var failWork=Path.Combine(scratch,"fail-work");
        Directory.CreateDirectory(failRoot); Directory.CreateDirectory(failPayload); Directory.CreateDirectory(failWork);
        foreach(var file in new[]{"a.txt","b.txt"}) {
            File.WriteAllText(Path.Combine(failRoot,file),"old "+file);
            File.WriteAllText(Path.Combine(failPayload,file),"new "+file);
        }
        var failedTransaction=Activator.CreateInstance(type,new object[]{failRoot,failPayload,failWork});
        var changes=(List<string>)type.GetField("changes",InstancePrivate).GetValue(failedTransaction);
        var failed=false;
        using(File.Open(Path.Combine(failRoot,changes.Last()),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
            try { type.GetMethod("Apply").Invoke(failedTransaction,null); }
            catch(TargetInvocationException error) { failed=error.InnerException is IOException; }
        }
        Need(failed,"Locked-file application unexpectedly succeeded");
        type.GetMethod("Rollback").Invoke(failedTransaction,null);
        foreach(var file in new[]{"a.txt","b.txt"}) Need(File.ReadAllText(Path.Combine(failRoot,file))=="old "+file,"Partial-failure rollback");
        // The old helper runs old code, so a new EXE cannot repair its ZIP checks.
        var previous=Assembly.LoadFile(oldAssembly);
        var old=previous.GetType("ReleaseUpdate");
        var oldLayout=previous.GetName().Version.Major==1&&previous.GetName().Version.Minor<5;
        var rejected=false;
        try { old.GetMethod("ExtractPackage",StaticPrivate).Invoke(null,new object[]{zip,Path.Combine(scratch,"old-updater-payload")}); }
        catch(TargetInvocationException error) { if(!oldLayout) throw; rejected=error.InnerException is InvalidDataException && error.InnerException.Message.Contains("winws.exe"); }
        Need(rejected==oldLayout,oldLayout?"Expected old updater to reject new layout":"Previous zapret2 updater must accept the new package");
        // An omitted native dependency is rejected before installation.
        var broken=Path.Combine(scratch,"missing-blob.zip"); File.Copy(zip,broken);
        using(var archive=ZipFile.Open(broken,ZipArchiveMode.Update)) { archive.GetEntry("engine/ACTIVE_GAME_UDP.bin").Delete(); }
        rejected=false;
        try { update.GetMethod("ExtractPackage",StaticPrivate).Invoke(null,new object[]{broken,Path.Combine(scratch,"broken-payload")}); }
        catch(TargetInvocationException error) { rejected=error.InnerException is InvalidDataException; }
        Need(rejected,"Incomplete package accepted");
        foreach(var dependency in new[]{"profiles/aws-game-ip.txt","engine/zapret2/breakwall-game.lua",
            "engine/quic_initial_dbankcloud_ru_v2.bin","engine/quic_initial_steamcommunity_com.bin",
            "engine/quic_initial_www_google_com_2.bin","engine/quic_initial_www_google_com_3.bin",
            "engine/tls_clienthello_www_google_com_2.bin","engine/tls_clienthello_www_google_com_3.bin","engine/zapret2/quic-upgrade.lua","engine/quic_initial_trueconf_ru.bin"}) {
            var missing=Path.Combine(scratch,"missing-"+Path.GetFileName(dependency)+".zip"); File.Copy(zip,missing);
            using(var archive=ZipFile.Open(missing,ZipArchiveMode.Update)) { archive.GetEntry(dependency).Delete(); }
            rejected=false;
            try { update.GetMethod("ExtractPackage",StaticPrivate).Invoke(null,new object[]{missing,Path.Combine(scratch,"missing-"+Path.GetFileName(dependency))}); }
            catch(TargetInvocationException error) { rejected=error.InnerException is InvalidDataException; }
            Need(rejected,"Missing Flowseal 2.0 dependency accepted: "+dependency);
        }
        // Keep path traversal protection in the new package layout.
        var traversal=Path.Combine(scratch,"traversal.zip");
        using(var archive=ZipFile.Open(traversal,ZipArchiveMode.Create)) using(var writer=new StreamWriter(archive.CreateEntry("../escape.txt").Open())) writer.Write("bad");
        rejected=false;
        try { update.GetMethod("ExtractPackage",StaticPrivate).Invoke(null,new object[]{traversal,Path.Combine(scratch,"traversal-payload")}); }
        catch(TargetInvocationException error) { rejected=error.InnerException is InvalidDataException; }
        Need(rejected&&!File.Exists(Path.Combine(scratch,"escape.txt")),"ZIP traversal protection");
        Console.WriteLine("UPDATER: NEW PACKAGE, APPLY, RETIREMENT, ROLLBACK, PARTIAL FAILURE, CUSTOM FILE, MISSING DEPENDENCY, TRAVERSAL OK; PREVIOUS VERSION COMPATIBILITY CHECKED");
    }
}
