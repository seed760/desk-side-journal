# Optional live acceptance run. Uses a fresh synthetic journal and the official API only.
param()
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$versionFile = Join-Path $project 'src\ReleaseInfo.cs'
$version = [regex]::Match([IO.File]::ReadAllText($versionFile), 'Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
$exe = Join-Path $project ("dist\v" + $version + "\ZhihuDeskPet.exe")
if (!(Test-Path -LiteralPath $exe)) { throw 'Build the current application first.' }
$key = [Environment]::GetEnvironmentVariable('deepseek-key', 'User')
if ([string]::IsNullOrWhiteSpace($key)) { throw 'Windows user variable deepseek-key is unavailable.' }
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$fixture = Join-Path $tempRoot ('ZhihuPet-diary-live-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
try {
    $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $type = $asm.GetType('ZhihuPet.CompanionService', $true)
    $constructor = $type.GetConstructor([type[]]@([string],[string]))
    $card = '你是岚，同桌，实话实说。你爱保留自己的小回忆，会记住两个人心照不宣的习惯。'
    $prefs = '{"DiaryReviewFrequency":"manual","AllowPublicBrowsing":false,"DisablePublicSearch":true,"DisableExternalImages":true,"ModelProfile":false,"AllowZhihuReading":false,"MuteLetters":true}'
    [IO.File]::WriteAllText((Join-Path $fixture 'desktop.json'), $prefs)
    $service = $constructor.Invoke(@([string]$card, [string]$fixture))
    if ($service.History.Count -ne 0 -or $service.ActivePersona.Prompt -ne $card) { throw 'Synthetic journal initialization failed.' }
    # Observe actual tool choices and usage in this test process. Keep only counts and function names.
    Add-Type -ReferencedAssemblies System.Net.Http,System.Web.Extensions -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
public sealed class DiaryLiveMeter : HttpClientHandler {
    public long Input, Output;
    public int Calls;
    public readonly List<string> Tools = new List<string>();
    public readonly List<string> Replies = new List<string>();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        if (request.RequestUri.Scheme != "https" || request.RequestUri.Host != "api.deepseek.com")
            throw new InvalidOperationException("Unexpected destination in live diary test.");
        var response = await base.SendAsync(request, token).ConfigureAwait(false);
        Interlocked.Increment(ref Calls);
        if (response.IsSuccessStatusCode) {
            var raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var json = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string,object>;
            object counts;
            if (json.TryGetValue("usage",out counts) && counts is Dictionary<string,object>) {
                var usage = (Dictionary<string,object>)counts;
                Interlocked.Add(ref Input, Convert.ToInt64(usage["prompt_tokens"]));
                Interlocked.Add(ref Output, Convert.ToInt64(usage["completion_tokens"]));
            }
            var choice = ((object[])json["choices"]).OfType<Dictionary<string,object>>().First();
            var message = (Dictionary<string,object>)choice["message"];
            lock (Replies) Replies.Add(Convert.ToString(choice["finish_reason"]));
            object list;
            if (message.TryGetValue("tool_calls", out list) && list is object[])
                lock (Tools) foreach (var call in ((object[])list).OfType<Dictionary<string,object>>())
                    Tools.Add((string)((Dictionary<string,object>)call["function"])["name"]);
        } else lock (Replies) Replies.Add("HTTP " + (int)response.StatusCode);
        return response;
    }
}
'@
    $meter = New-Object DiaryLiveMeter
    $meter.AllowAutoRedirect = $false
    $meter.UseCookies = $false
    $client = New-Object System.Net.Http.HttpClient -ArgumentList $meter
    $client.Timeout = [TimeSpan]::FromSeconds(90)
    $field = $type.GetField('Client', [Reflection.BindingFlags]'Static, NonPublic')
    $field.SetValue($null, $client)
    $api = $service.ActiveProfile
    [void]$service.SaveProfile($api.Id, '验收', 'https://api.deepseek.com', 'deepseek-flash', $key, $true)
    $key = $null
    $ct = [Threading.CancellationToken]::None
    $signal = '有个咱俩的习惯。以后我只发一个句号，就表示我想安静坐一会儿。你把一杯茶放旁边就好。咱们叫它句号通行证吧。'
    $snow = '我还没有看过雪。明年如果顺利去日本留学，等我第一次亲眼看到下雪，我就来讲给你听。'
    foreach ($line in @($signal, $snow, '我去取个快递，一会儿回来。')) {
        [void]$service.SendAsync($line, $ct).GetAwaiter().GetResult()
    }
    $flags = [Reflection.BindingFlags]'Instance, NonPublic'
    $review = $type.GetMethod('ReviewDiaryAsync', $flags)
    $world = $type.GetMethod('GetDiaryWorld', $flags)
    $evidence = $type.GetMethod('GetDiaryEvidence', $flags)
    $work = $type.GetMethod('GetDiaryWork', $flags)
    $owner = [string]$service.ActivePersona.Id
    # A marked episode can be its own batch. Let the writer see the other episodes too.
    for ($batch = 0; $batch -lt 3; $batch++) {
        $pending = $work.Invoke($service, @($owner, [int]12, $false))
        if ($pending.GetType().GetField('Sources').GetValue($pending).Count -eq 0) { break }
        $changed = $review.Invoke($service, @($ct)).GetAwaiter().GetResult()
        if ($changed -lt 0) { throw $type.GetProperty('MemoryLearningStatus', $flags).GetValue($service, $null) }
    }
    $service = $constructor.Invoke(@([string]$card, [string]$fixture))
    $owner = $service.ActivePersona.Id
    $snapshot = $world.Invoke($service, @([string]$owner))
    $snowPages = @()
    $signals = @()
    foreach ($page in $snapshot.Pages) {
        $quotes = $evidence.Invoke($service, @([string]$owner, [string]$page.Id))
        Write-Output ('日记 · {0} · {1}% · {2} 条出处' -f $page.Title, $page.Strength, $quotes.Count)
        if (@($quotes | Where-Object { $_.Role -eq 'user' -and $_.Text -ceq $signal }).Count) { $signals += $page }
        if (@($quotes | Where-Object { $_.Role -eq 'user' -and $_.Text -ceq $snow }).Count) {
            $snowPages += $page
            if (@($quotes | Where-Object { $_.Role -eq 'assistant' }).Count -eq 0) { throw 'Snow page has no corresponding visible assistant speech.' }
        }
    }
    if ($snowPages.Count -eq 0) { throw 'No written page traced back to the original snow message.' }
    # Remove the two easier routes in this fixture so recall can only pass with tool evidence.
    # A real user never has to hand-edit a journal to retrieve an old page.
    $store = Join-Path $fixture 'companion.json'
    Add-Type -AssemblyName System.Web.Extensions
    $json = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $json.MaxJsonLength = [int]::MaxValue
    $archive = $json.DeserializeObject([IO.File]::ReadAllText($store))
    $character = @($archive['Characters'] | Where-Object { $_['Id'] -eq $owner })[0]
    $character['Continuity'] = @{CoveredTurns=$character['Turns'].Count; Text='之前的话题暂告一段落。'}
    [IO.File]::WriteAllText($store, $json.Serialize($archive))
    $service = $constructor.Invoke(@([string]$card, [string]$fixture))
    if ($signals.Count -gt 0) {
        # Exercise the inner band even when this particular writer assigned the habit a lower strength.
        $hasNaturalAnchor = @($signals | Where-Object { $_.Strength -gt 70 }).Count -gt 0
        if (!$hasNaturalAnchor) {
            $signalIds = @($signals | ForEach-Object { $_.Id })
            foreach ($page in $character['Diary']['Pages']) { if ($signalIds -contains $page['Id']) { $page['Strength'] = 85 } }
            [IO.File]::WriteAllText($store, $json.Serialize($archive))
            $service = $constructor.Invoke(@([string]$card, [string]$fixture))
            Write-Output '本次模型把句号放在中圈或外圈；测试单独把这页调到 85% 验证内圈。'
        }
        $tea = $service.SendAsync('。', $ct).GetAwaiter().GetResult()
        Write-Output ('对句号的实际回应：' + $tea)
    }
    $archive = $json.DeserializeObject([IO.File]::ReadAllText($store))
    $character = @($archive['Characters'] | Where-Object { $_['Id'] -eq $owner })[0]
    foreach ($page in $character['Diary']['Pages']) { $page['Strength'] = 35 }
    $character['Continuity'] = @{CoveredTurns=$character['Turns'].Count; Text='之前的话题暂告一段落。'}
    [IO.File]::WriteAllText($store, $json.Serialize($archive))
    $service = $constructor.Invoke(@([string]$card, [string]$fixture))
    $toolOffset = $meter.Tools.Count
    $replyOffset = $meter.Replies.Count
    $answer = $service.SendAsync('翻翻你的日记，我们以前说的关于雪的那件事是什么？我当时的原话呢？', $ct).GetAwaiter().GetResult()
    $last = $service.History | Select-Object -Last 1
    $matchesPage = @($snowPages | Where-Object { $last.DiaryPageIds -contains $_.Id }).Count -gt 0
    Write-Output ('日记出处随实际回复保存：{0}；最后一次聊天请求输入 {1} token。' -f $matchesPage, $last.ContextReceipt.Tokens)
    Write-Output $answer
    $chosen = @($meter.Tools | Select-Object -Skip $toolOffset)
    Write-Output ('本题实际工具：{0}。整场 {1} 次请求，输入 {2}、输出 {3} token。' -f ($chosen -join ' → '), $meter.Calls, $meter.Input, $meter.Output)
    Write-Output ('本题接口回执：' + (@($meter.Replies | Select-Object -Skip $replyOffset) -join ' → '))
    if ($chosen -notcontains 'search_diary' -or $chosen -notcontains 'open_diary') { throw 'The model did not search and open the diary in this recall turn.' }
    if (!$matchesPage -or !$answer.Contains($snow)) { throw 'Live recall did not quote the requested original from the snow page.' }
    $comment = $answer.Replace($snow, '')
    if ($comment -match '雪也?还没下|你还没去日本|你已经到了日本') { throw 'The reply added an unverified present-day outcome.' }
}
finally {
    $key = $null
    if ($client) { $client.Dispose() }
    if ((Split-Path ([IO.Path]::GetFullPath($fixture)) -Parent) -eq $tempRoot -and
        (Split-Path $fixture -Leaf) -match '^ZhihuPet-diary-live-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
