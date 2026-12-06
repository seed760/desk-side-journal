# Optional paid comparison. Run once normally and once with -Legacy in separate PowerShell processes.
param([switch]$Legacy,[switch]$TopicsOnly,[switch]$ReviewExistingDiary,[switch]$ReviewPatrol,[switch]$ReviewSplitTurn,[switch]$ReviewWindow)
$ErrorActionPreference = 'Stop'
if (($ReviewExistingDiary -or $ReviewPatrol) -and ($Legacy -or $TopicsOnly) -or ($ReviewExistingDiary -and $ReviewPatrol)) { throw 'Choose exactly one type of diary review or a compaction comparison.' }
if ($ReviewSplitTurn -and ($Legacy -or $TopicsOnly -or $ReviewExistingDiary -or $ReviewPatrol)) { throw 'Run the split-turn check by itself.' }
if ($ReviewWindow -and ($Legacy -or $TopicsOnly -or $ReviewExistingDiary -or $ReviewPatrol -or $ReviewSplitTurn)) { throw 'Run the agreement window check by itself.' }
$project = Split-Path $PSScriptRoot -Parent
$version = [regex]::Match([IO.File]::ReadAllText((Join-Path $project 'src/ReleaseInfo.cs')), 'Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
if ($Legacy) { $version = '0.33.1' }
$binary = Join-Path $project ("dist/v" + $version + "/ZhihuDeskPet.exe")
if (!(Test-Path -LiteralPath $binary -PathType Leaf)) { throw "Missing comparison binary for v$version." }
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($binary))
$serviceType = $assembly.GetType('ZhihuPet.CompanionService', $true)
$flags = [Reflection.BindingFlags]'Instance, NonPublic, Public'
$ct = [Threading.CancellationToken]::None
Add-Type -ReferencedAssemblies System.Net.Http,System.Web.Extensions -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
public sealed class CompactionLiveMeter : HttpClientHandler {
    public long Input, Output, Cached;
    public int Calls;
    public List<string> TurnNotes = new List<string>();
    public string LastContent;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
        if (request.RequestUri.Scheme!="https" || request.RequestUri.Host!="api.deepseek.com" ||
            !request.RequestUri.IsDefaultPort || request.RequestUri.AbsolutePath.TrimEnd('/')!="/chat/completions")
            throw new InvalidOperationException("Unexpected test destination.");
        string key=Environment.GetEnvironmentVariable("deepseek-key",EnvironmentVariableTarget.User);
        if (String.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Missing deepseek-key.");
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        var serializer=new JavaScriptSerializer();
        var data=(Dictionary<string,object>)serializer.DeserializeObject(await request.Content.ReadAsStringAsync().ConfigureAwait(false));
        var messages=(object[])data["messages"];
        foreach (var message in messages.Cast<Dictionary<string,object>>()) {
            var text=message["content"] as string;
            if (Equals(message["role"],"user") && text!=null && text.StartsWith("【本轮手记】\n",StringComparison.Ordinal)) {
                TurnNotes.Add(text);
                break;
            }
        }
        var response=await base.SendAsync(request,token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            var envelope=serializer.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) as Dictionary<string,object>;
            object rawError, message;
            var error=envelope!=null && envelope.TryGetValue("error",out rawError) ? rawError as Dictionary<string,object> : null;
            string reason=error!=null && error.TryGetValue("message",out message) ? Convert.ToString(message) : "";
            throw new InvalidOperationException("Official endpoint returned HTTP "+(int)response.StatusCode+" after "+Calls+" successful calls. "+reason);
        }
        var result=(Dictionary<string,object>)serializer.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        var choice=(Dictionary<string,object>)((object[])result["choices"])[0];
        var answer=(Dictionary<string,object>)choice["message"];
        LastContent=Convert.ToString(answer["content"]);
        var usage=(Dictionary<string,object>)result["usage"];
        Input+=Convert.ToInt64(usage["prompt_tokens"]); Output+=Convert.ToInt64(usage["completion_tokens"]); Calls++;
        if (usage.ContainsKey("prompt_cache_hit_tokens")) Cached+=Convert.ToInt64(usage["prompt_cache_hit_tokens"]);
        return response;
    }
    public static string Roll(Type service,string prior,string[] bodies,int firstRow) {
        var flags=BindingFlags.NonPublic|BindingFlags.Static;
        var send=service.GetMethod("RequestReply",flags);
        var batch=new List<Dictionary<string,string>>();
        for(int i=0;i<bodies.Length;i++) {
            var assistant=i%2==1;
            var time=new DateTime(2025,11,21,16,0,0).AddMinutes(firstRow+i);
            batch.Add(new Dictionary<string,string>{{"role",assistant?"assistant":"user"},
                {"content","【手记·"+(assistant?"知乎娘回复":"用户发送")+"｜北京时间 "+time.ToString("yyyy-MM-dd HH:mm")+"】\n"+bodies[i]}});
        }
        Func<List<Dictionary<string,string>>,CancellationToken,Task<string>> write=(messages,ct)=>(Task<string>)send.Invoke(null,new object[]{
            new Uri("https://api.deepseek.com/chat/completions"),"deepseek-flash","synthetic-placeholder",messages,ct,1800,null,false,"off",null});
        var method=service.GetMethod("SummarizeBatch",flags);
        return ((Task<string>)method.Invoke(null,new object[]{prior,batch,1800,write,CancellationToken.None})).GetAwaiter().GetResult();
    }
}
'@
$meter = New-Object CompactionLiveMeter
$meter.AllowAutoRedirect = $false
$meter.UseCookies = $false
$client = New-Object System.Net.Http.HttpClient -ArgumentList $meter
$client.Timeout = [TimeSpan]::FromSeconds(90)
$serviceType.GetField('Client',[Reflection.BindingFlags]'Static,NonPublic').SetValue($null,$client)
$root = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$path = Join-Path $root ('Pet-compaction-live-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($path)
$json = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$json.MaxJsonLength = [int]::MaxValue
$card = '你叫小岚，是一起读书的同桌，说话坦率。'
$lines = @(
    '我没看过雪。明年准备去日本留学，行李还在列单子，这次翻出了一条蓝围巾。', '等你第一次亲眼看见雪，再讲给我听，好不好？没去过的地方我也不敢替你想象。',
    '好，等我在日本第一次看到下雪，我会讲给你听。还没说要拍照呢，我想把当时是什么感觉告诉你。','我等你讲。有没有照片都行，那是你自己看到的第一场雪。',
    '还有个很小的事。有时短短的回复末尾只落一个句号，我会觉得有点疏远。手写信就不会，是聊天的时候偶尔有这种感觉。','我知道了。短消息的句号有时候会让你读着有距离感，我写信和聊天的时候可以慢慢找到各自的节奏。',
    '我还想再说说昨天那个句号。','嗯，你接着讲，我在听。',
    '补充一下，句号你按自己的节奏来就好。上次我是在说自己的感觉，完全没打算规定你该怎么写，也不用特意把以前写过的都改一遍。','好。你说了你的感觉，也留给我自己决定的余地。以后要是哪一次读着特别生分，你可以就说那一次。',
    '比如有时我想把你写的一句完整的话抄进本子，那时就希望标点也照原样。平常聊天你像你自己就行。','那抄原话的时候，我们就一起尊重当时的文字，一个标点也有它在那一刻的位置。',
    '我订的那包做书签用的蓝纸一直在路上，快递还在中转。', '你订的是做书签的纸。我还记得你说担心折角，等拆开再看包得好不好。',
    '终于到了！我在楼下拆开了。纸的四角都很平整，蓝的那层包在最里面。留学还要再准备一阵，这两件事可差得远。','原来是那包书签纸到了，路上没压出折痕。你去日本的行程还有一阵子。',
    '后来我真的到日本了，刚放好行李，这边还没见到雪。书签我也带来了，就夹在那本笔记里。','那现在知道的是你已经到了。雪还没看见，什么时候有想说的再告诉我。',
    '给我留个位子，我倒杯水回来。','给你留着。'
)
function New-FixtureService([string]$dir,[switch]$Writing) {
    $ctor = $serviceType.GetConstructor([type[]]@([string],[string]))
    $service = $ctor.Invoke(@($card,$dir))
    if ($service.ActivePersona.Prompt -cne $card) { throw 'Fixture isolation check failed.' }
    if (!$Writing) { $null = $serviceType.GetMethod('StopMemoryLearning',$flags).Invoke($service,@()) }
    return $service
}
function Field($item,[string]$name) { $item.GetType().GetField($name,$flags).GetValue($item) }
function Usage([string]$label,$before) {
    Write-Output ('{0}: {1} requests, input {2}, output {3}, cache hits {4} tokens' -f $label,($meter.Calls-$before[0]),($meter.Input-$before[1]),($meter.Output-$before[2]),($meter.Cached-$before[3]))
}
try {
    $prefs = '{"DiaryReviewFrequency":"manual","ModelBond":false,"ModelProfile":false,"DisablePublicSearch":true,"DisableExternalImages":true,"AllowPublicBrowsing":false,"MuteLetters":true}'
    [IO.File]::WriteAllText((Join-Path $path 'desktop.json'),$prefs)
    $service = New-FixtureService $path
    if ($service.History.Count) { throw 'Expected an empty synthetic history.' }
    $null = $service.SaveProfile($service.ActiveProfile.Id,'Synthetic','https://api.deepseek.com','deepseek-flash','synthetic-placeholder',$true)
    $store = Join-Path $path 'companion.json'
    if ($ReviewWindow) {
        # Only fictional dialogue created here reaches the official endpoint. Both agreements
        # predate the saved cursor. The correction is on the retained side, among 75 rounds.
        $state=$json.DeserializeObject([IO.File]::ReadAllText($store))
        $persona=$state['Characters'][0]
        $rounds=@(
            @{User='我觉得收尾的叹号看着有点凶。以后先别用叹号了。'; Reply='好，我记下你为什么在意了。'},
            @{User='等山上的邮局开门，我给你寄一张明信片。'; Reply='等你写好寄出来。'}
        )
        $pages=@()
        $kinds=@('boundary','promise')
        $titles=@('语气记号','山上的邮局')
        for ($i=0;$i -lt 2;$i++) {
            $pages+=@{Id="window-star-$i";Title=$titles[$i];Text=$rounds[$i].User;Reason='我们当时说过的话';Kind='experience';Strength=55;
                EvidenceIds=@("window-u$i"); Agreement=@{Status='active';Scope='scene';Scene=@('在聊天里收尾','等邮局开门后')[$i];Duration='ongoing';
                    Kind=$kinds[$i];Speaker='user';Line=$rounds[$i].User;Reason='当时说定的事';Quotes=@(@{Id="window-u$i";Role='user';Quote=$rounds[$i].User})}}
        }
        $filler='白纸上有一个浅蓝色三角形。我把这一排的宽度抄在方格本里，纸边压了一块小石头。'
        for ($i=0;$i -lt 4;$i++) { $rounds+=@{User=("这一页是第"+$i+"次比对。"+$filler*10);Reply='我看到了这份形状记录。'} }
        $cut=$rounds.Count*2
        $changeId="window-u"+$rounds.Count
        $rounds+=@{User='关于当初说叹号显得凶，我现在还是偶尔这么觉得。但你以后用不用叹号，照你自己的节奏就好，我收回那个禁令。';Reply='我记得你的感受，怎么用标点我自己来决定。'}
        for ($i=1;$i -lt 75;$i++) { $rounds+=@{User="空白便笺第 $i 张。";Reply='嗯。'} }
        $turns=@()
        for ($i=0;$i -lt $rounds.Count;$i++) {
            $at=[datetime]::new(2025,11,21,8,0,0,[DateTimeKind]::Utc).AddMinutes(2*$i)
            $turns+=@{Role='user';Content=$rounds[$i].User;DiaryMessageId="window-u$i";SentAtUtc=$at;DiaryConsidered=$true}
            $turns+=@{Role='assistant';Content=$rounds[$i].Reply;DiaryMessageId="window-a$i";SentAtUtc=$at.AddMinutes(1);DiaryShown=@(-1);DiaryConsidered=$true}
        }
        $persona['Turns']=$turns
        $persona['CompletedRounds']=$rounds.Count
        $persona['Diary']=@{Pages=$pages;Links=@();Visits=@()}
        $persona['Continuity']=@{CoveredTurns=4;Topics=@()}
        [IO.File]::WriteAllText($store,$json.Serialize($state))
        $service=New-FixtureService $path
        $preview=$serviceType.GetMethod('PreviewCompaction',$flags).Invoke($service,@([int]75))
        if (!(Field $preview 'CanCompact')) { throw (Field $preview 'Reason') }
        $result=$serviceType.GetMethod('CompactConversationAsync',$flags).Invoke($service,@($preview,$ct)).GetAwaiter().GetResult()
        if (!(Field $result 'Success')) { throw (Field $result 'Message') }
        $after=$json.DeserializeObject([IO.File]::ReadAllText($store))['Characters'][0]
        $afterPages=@($after['Diary']['Pages'])
        $mark=@($afterPages | Where-Object { $_['Id'] -eq 'window-star-0' })[0]
        $mail=@($afterPages | Where-Object { $_['Id'] -eq 'window-star-1' })[0]
        if ((Field $result 'ReviewedAgreementPages') -lt 2 -or $after['Continuity']['CoveredTurns'] -ne $cut -or
            $after['Turns'].Count -ne $turns.Count -or $mail['Agreement']['Status'] -ne 'active' -or
            $mail['Agreement']['Line'] -ne $pages[1].Agreement.Line -or $mark['EvidenceIds'] -notcontains $changeId) {
            throw 'The 75-round window, coverage, retained quote or untouched promise failed.'
        }
        $understanding=$mark['Agreement']['Line']
        Write-Output ("Updated agreement on original star: "+$understanding)
        if ($mark['Agreement']['Status'] -ne 'ended' -and $understanding -notmatch '自行|自己|自由|节奏|可以用|可以使用|随意|自定|随我|由我|放宽') {
            throw 'Review did not lift the old prohibition.'
        }
        Usage 'official synthetic agreement review, 75 retained rounds' @(0,0,0)
        return
    }
    if ($ReviewExistingDiary -or $ReviewPatrol -or $ReviewSplitTurn) {
        # Old-style diary pages with real chat sources but no structured agreement on any page.
        # Mark the originals as already processed so this reaches the same old-page review as the UI.
        $events = @(
            @{ Title='称呼'; User='我们以后私下聊天就叫我阿岚吧，我喜欢这个称呼。'; Reply='好，阿岚。'; Kind='preference' },
            @{ Title='日本的初雪'; User='等我在日本第一次看见雪，我就写信告诉你。'; Reply='好，我等你讲。'; Kind='promise' },
            @{ Title='窗台'; User='那天我把蓝杯子放在窗台上了。'; Reply='嗯，我记得你提过那只杯子。'; Kind='experience' }
        )
        $state = $json.DeserializeObject([IO.File]::ReadAllText($store))
        $persona = $state['Characters'][0]
        $turns = @()
        $pages = @()
        for ($i=0; $i -lt $events.Count; $i++) {
            $sampleEvent = $events[$i]
            $at = [DateTime]::UtcNow.Date.AddDays(-12+$i)
            $turns += @{Role='user'; Content=$sampleEvent.User; DiaryMessageId="u$i"; SentAtUtc=$at; DiaryConsidered=$true}
            $turns += @{Role='assistant'; Content=$sampleEvent.Reply; DiaryMessageId="a$i"; SentAtUtc=$at.AddMinutes(1); DiaryShown=@(-1); DiaryConsidered=$true}
            $pages += @{Id="fixture-page-$i"; Title=$sampleEvent.Title; Kind=$sampleEvent.Kind; Text=$sampleEvent.User;
                Reason='那天的谈话'; Strength=62; UpdatedAtUtc=$at.ToString('o'); EvidenceIds=@("u$i","a$i")}
        }
        $persona['Continuity']=@{CoveredTurns=$turns.Count; Text='Earlier conversations were summarized by an older version.'}
        if ($ReviewSplitTurn) {
            # Like a saved compression with only one side deferred. The user's words establish both agreements.
            $persona['Continuity']['LegacyAgreementEnd']=0
            $persona['Continuity']['DeferredAgreementSources']=@('a0','a1','a2')
            for ($i=0; $i -lt 75; $i++) {
                $at=[DateTime]::UtcNow.Date.AddDays(-2).AddMinutes(2*$i)
                $turns += @{Role='user'; Content="刚翻到第 $i 页。"; DiaryMessageId="kept-u$i"; SentAtUtc=$at; DiaryConsidered=$true}
                $turns += @{Role='assistant'; Content='嗯。'; DiaryMessageId="kept-a$i"; SentAtUtc=$at.AddMinutes(1); DiaryShown=@(-1); DiaryConsidered=$true}
            }
        }
        $persona['Turns']=$turns
        $persona['CompletedRounds']=[int]($turns.Count/2)
        $persona['Diary']=@{Pages=$pages; Links=@(); Visits=@(); ReviewOffset=0}
        [IO.File]::WriteAllText($store,$json.Serialize($state))
        $service=New-FixtureService $path -Writing
        if ($ReviewPatrol) {
            $watch=[Diagnostics.Stopwatch]::StartNew()
            $result=$serviceType.GetMethod('ReviewDiaryAsync',$flags).Invoke($service,@($ct)).GetAwaiter().GetResult()
            $watch.Stop()
            Usage 'ordinary patrol / 3 old pages' @(0,0,0,0)
            Write-Output ('Elapsed {0:N1} seconds' -f $watch.Elapsed.TotalSeconds)
            $diary=$json.DeserializeObject([IO.File]::ReadAllText($store))['Characters'][0]['Diary']
            $visits=@($diary['Visits'] | Where-Object { $_['Kind'] -eq '复核' } | ForEach-Object { $_['PageId'] } | Sort-Object -Unique)
            if ($result -lt 0 -or !$meter.Calls -or (Compare-Object @($pages | ForEach-Object { $_['Id'] }) $visits)) {
                throw ('Expected a complete patrol of the three synthetic pages. '+$serviceType.GetProperty('MemoryLearningStatus',$flags).GetValue($service,$null))
            }
            if (@($diary['Pages'] | Where-Object { $_['Agreement'] }).Count) { throw 'Ordinary patrol unexpectedly extracted a structured agreement.' }
            return
        }
        $result=$serviceType.GetMethod('BackfillLegacyAgreementsAsync',$flags).Invoke($service,@($ct)).GetAwaiter().GetResult()
        Usage 'backfill of old compressed dialogue' @(0,0,0,0)
        if ($result -lt 0) {
            Write-Output ('Last model draft for the synthetic fixture: '+$meter.LastContent)
            throw ($serviceType.GetProperty('MemoryLearningStatus',$flags).GetValue($service,$null))
        }
        $reviewed=$json.DeserializeObject([IO.File]::ReadAllText($store))['Characters'][0]['Diary']
        $active=@($reviewed['Pages'] | Where-Object { $_['Agreement'] -and $_['Agreement']['Status'] -eq 'active' })
        Write-Output ('Started with 3 ordinary pages and no agreements. Saved pages: {0}; active agreements: {1}.' -f $reviewed['Pages'].Count,$active.Count)
        if ($meter.Calls -eq 0 -or $reviewed['Pages'].Count -ne $pages.Count) { throw 'Expected a model review of the original three pages.' }
        $expected=@('fixture-page-0','fixture-page-1')
        if (Compare-Object $expected @($active | ForEach-Object { $_['Id'] })) {
            throw 'Expected only the private name and snow promise to acquire agreements on their existing pages.'
        }
        foreach ($p in $active) { Write-Output ('[{0}] {1}' -f $p['Agreement']['Scope'],$p['Agreement']['Line']) }
        if ($ReviewSplitTurn) {
            foreach ($i in 0,1) {
                $page=$active | Where-Object { $_['Id'] -eq "fixture-page-$i" }
                if (!@($page['Agreement']['Quotes'] | Where-Object { $_['Id'] -eq "u$i" }).Count) { throw 'Expected the actual words of the user who made each agreement.' }
            }
            $calls=$meter.Calls
            $second=$serviceType.GetMethod('BackfillLegacyAgreementsAsync',$flags).Invoke($service,@($ct)).GetAwaiter().GetResult()
            if ($second -ne 0 -or $meter.Calls -ne $calls) { throw 'A completed repair was scheduled again.' }
            $final=$json.DeserializeObject([IO.File]::ReadAllText($store))['Characters'][0]
            if ($final['Turns'].Count -ne $turns.Count -or $final['Continuity']['CoveredTurns'] -ne 6) { throw 'The saved compression boundary or retained turns changed.' }
            Write-Output 'All 75 recent rounds retained; a second click made zero requests.'
        }
        return
    }
    $prior = ''
    $start = 0
    $stage = 0
    foreach ($end in @(6,12,18)) {
        $stage++
        $state = $json.DeserializeObject([IO.File]::ReadAllText($store))
        $persona = $state['Characters'][0]
        $rows = @()
        for ($i=0; $i -lt $end+2; $i++) {
            $assistant = ($i % 2 -eq 1)
            $row = @{Role=@('user','assistant')[[int]$assistant];Content=$lines[$i];DiaryMessageId=('source{0:d2}' -f $i);
                SentAtUtc=[datetime]::new(2025,11,21,8,0,0,[DateTimeKind]::Utc).AddMinutes($i)}
            if ($assistant) { $row['DiaryShown']=@(-1) }
            $rows += $row
        }
        $persona['Turns'] = $rows
        $persona['CompletedRounds'] = $rows.Count/2
        [IO.File]::WriteAllText($store,$json.Serialize($state))
        $before = @($meter.Calls,$meter.Input,$meter.Output,$meter.Cached)
        $service = New-FixtureService $path
        if ($Legacy) {
            $prior = [CompactionLiveMeter]::Roll($serviceType,$prior,[string[]]$lines[$start..($end-1)],$start)
            $persona['Continuity'] = @{CoveredTurns=$end;Text=$prior}
            [IO.File]::WriteAllText($store,$json.Serialize($state))
            Write-Output $prior
        } else {
            $preview = $serviceType.GetMethod('PreviewCompaction',$flags).Invoke($service,@([int]1))
            if (!(Field $preview 'CanCompact')) { throw (Field $preview 'Reason') }
            $result = $serviceType.GetMethod('CompactConversationAsync',$flags).Invoke($service,@($preview,$ct)).GetAwaiter().GetResult()
            if (!(Field $result 'Success')) {
                Write-Output ('Synthetic model output: '+$meter.LastContent)
                throw (Field $result 'Message')
            }
            $state = $json.DeserializeObject([IO.File]::ReadAllText($store))
            $checkpoint = $state['Characters'][0]['Continuity']
            if ($checkpoint['CoveredTurns'] -ne $end) { throw 'Unexpected checkpoint.' }
            foreach ($page in $checkpoint['Topics']) {
                Write-Output ('[{0}] {1} ({2})' -f $page['Title'],$page['Text'],($page['EvidenceIds'] -join ','))
            }
            $diary=$state['Characters'][0]['Diary']
            if ($diary) {
                foreach ($p in $diary['Pages']) {
                    if ($p['Agreement']) { Write-Output ('Agreement after compaction [{0}]: {1}' -f $p['Agreement']['Status'],$p['Agreement']['Line']) }
                }
            }
            $snow = @($checkpoint['Topics'] | Where-Object { $_['EvidenceIds'] -contains 'source02' })
            if ($stage -eq 1) { $firstSnow = @($snow | ForEach-Object { $json.Serialize($_) }) }
            if ($stage -eq 2) { Write-Output ('Unrelated snow page preserved exactly: '+(@($snow | Where-Object {$firstSnow -ccontains $json.Serialize($_)}).Count -gt 0)) }
        }
        Usage "v$version / pass $stage / compaction" $before
        # A throwaway copy makes the next chat a real request without changing the shared comparison transcript.
        $copy = Join-Path $path "followup-$stage"
        [void][IO.Directory]::CreateDirectory($copy)
        foreach ($file in @('companion.json','desktop.json')) { Copy-Item -LiteralPath (Join-Path $path $file) -Destination $copy }
        $next = New-FixtureService $copy
        $before = @($meter.Calls,$meter.Input,$meter.Output,$meter.Cached)
        $reply = $next.SendAsync('接着刚才那句，简单应我一句就好。',$ct).GetAwaiter().GetResult()
        Usage "v$version / pass $stage / next chat" $before
        Write-Output $reply
        $start=$end
    }
    if (!$Legacy -and !$TopicsOnly) {
        $service=New-FixtureService $path -Writing
        $owner=$service.ActivePersona.Id
        $before=@($meter.Calls,$meter.Input,$meter.Output,$meter.Cached)
        for ($i=0;$i -lt 4;$i++) {
            $work=$serviceType.GetMethod('GetDiaryWork',$flags).Invoke($service,@($owner,[int]12,$false))
            if ((Field $work 'Sources').Count -eq 0) { break }
            $changed=$serviceType.GetMethod('ReviewDiaryAsync',$flags).Invoke($service,@($ct)).GetAwaiter().GetResult()
            if ($changed -lt 0) { throw $serviceType.GetProperty('MemoryLearningStatus',$flags).GetValue($service,$null) }
        }
        Usage 'diary and review' $before
        $state=$json.DeserializeObject([IO.File]::ReadAllText($store))
        $agreements=@($state['Characters'][0]['Diary']['Pages'] | ForEach-Object { if ($_['Agreement']) { $_['Agreement'] } })
        foreach ($agreement in $agreements) { Write-Output ('Agreement {0}/{1}: {2}' -f $agreement['Scope'],$agreement['Status'],$agreement['Line']) }
        $daily=@($agreements | Where-Object { $_['Status'] -eq 'active' -and $_['Scope'] -eq 'daily' })
        $service=New-FixtureService $path
        $count=$meter.TurnNotes.Count
        $before=@($meter.Calls,$meter.Input,$meter.Output,$meter.Cached)
        $reply=$service.SendAsync('晚安',$ct).GetAwaiter().GetResult()
        Usage 'goodnight after restart' $before
        $actual=@($meter.TurnNotes | Select-Object -Skip $count)
        $inPrompt=@($daily | Where-Object {
            $line=$_['Line']
            @($actual | Where-Object {
                $block=(@($_ -split "\n" | Where-Object { $_ -like '*平日 · *' -and $_.Contains($line) }) -join ' ')
                $block.Contains($line) -and $block -match '句号|标点' -and $block -match '疏远|距离|生分|冷淡|冷冰冰' -and $block -match '节奏|自在|自由|自己|自然'
            }).Count -gt 0
        })
        Write-Output ('Actual goodnight agreement carries both the feeling and the permission: '+($inPrompt.Count -gt 0))
        Write-Output $reply
        if ($inPrompt.Count -eq 0) { throw 'The live diary did not bring an active punctuation agreement into the goodnight request.' }
        if (@($daily | Where-Object { $_['Line'] -match '座位|位子|留座|倒水' }).Count) { throw 'A one-off favor was promoted to a daily agreement.' }
    }
} finally {
    $client.Dispose()
    if ((Split-Path ([IO.Path]::GetFullPath($path)) -Parent) -ceq $root -and (Split-Path $path -Leaf) -match '^Pet-compaction-live-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
