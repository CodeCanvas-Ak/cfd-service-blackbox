[CmdletBinding()]
param(
    [string] $RunnerBaseUri = 'http://127.0.0.1:43120',
    [int] $TimeoutSeconds = 900,
    [switch] $ClearKey
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$runner = [Uri]$RunnerBaseUri
if ($runner.Scheme -cne 'http' -or $runner.Host -cne '127.0.0.1' -or $runner.Port -ne 43120) {
    throw '仅允许访问本机 127.0.0.1:43120。'
}

$bstr = [IntPtr]::Zero
$plainKey = $null
$session = [Microsoft.PowerShell.Commands.WebRequestSession]::new()

function Invoke-Runner {
    param(
        [ValidateSet('GET', 'POST', 'PUT', 'DELETE')][string] $Method,
        [string] $Path,
        [AllowNull()][object] $Body = $null
    )
    $params = @{
        Method = $Method
        Uri = [Uri]::new($runner, $Path)
        WebSession = $session
        Headers = @{ 'Accept' = 'application/json' }
    }
    if ($null -ne $Body) {
        $params.ContentType = 'application/json'
        $params.Body = ($Body | ConvertTo-Json -Compress)
    }
    Invoke-RestMethod @params
}

try {
    # The service keeps the key in memory for its process lifetime. Prompt only
    # when the store is empty, so repeated runs reuse the same key.
    Invoke-Runner -Method GET -Path '/api/control-capability' | Out-Null
    $configured = Invoke-Runner -Method GET -Path '/api/ai-credentials/status'
    if ($ClearKey) {
        Invoke-Runner -Method DELETE -Path '/api/ai-credentials' | Out-Null
        '{"status":"UNKNOWN"}'
        return
    }
    if (-not $configured.configured) {
        $secureKey = Read-Host '输入 Youngala API Key（由本机服务使用当前 Windows 用户 DPAPI 加密保存）' -AsSecureString
        $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureKey)
        $plainKey = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
        if ([string]::IsNullOrWhiteSpace($plainKey)) { throw 'API Key 不能为空。' }
        Invoke-Runner -Method PUT -Path '/api/ai-credentials' -Body @{ api_key = $plainKey } | Out-Null
    }

    $started = Invoke-Runner -Method POST -Path '/api/runs' -Body @{ scenario_id = 'service.blackbox.ai-service-connectivity.v1' }
    $runId = [string]$started.run_id
    if ([string]::IsNullOrWhiteSpace($runId)) { throw 'AI 连通性检查未返回 run_id。' }

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds([Math]::Clamp($TimeoutSeconds, 5, 1800))
    do {
        Start-Sleep -Milliseconds 250
        $run = Invoke-Runner -Method GET -Path ('/api/runs/' + [Uri]::EscapeDataString($runId))
        $state = [string]$run.state
    } while ($state -in @('PENDING', 'RUNNING') -and [DateTimeOffset]::UtcNow -lt $deadline)

    $result = switch ($state) {
        'PASSED' { 'HEALTHY'; break }
        'FAILED' { 'ATTENTION'; break }
        default { 'UNKNOWN' }
    }
    $models = @{
        'AI-P021-GPT-5-6-SOL' = 'gpt-5.6-sol'
        'AI-P021-GPT-5-6-TERRA' = 'gpt-5.6-terra'
        'AI-P021-GPT-5-6-LUNA' = 'gpt-5.6-luna'
        'AI-P021-GPT-6-ASTRA' = 'gpt-6-astra'
        'AI-P021-GPT-6-SOL' = 'gpt-6-sol'
        'AI-P021-GPT-6-LUNA' = 'gpt-6-luna'
        'AI-P021-DEEPSEEK' = 'deepseek-chat'
    }
    $modelResults = @($run.steps | Where-Object { $models.ContainsKey([string]$_.case_id) } | ForEach-Object {
        [pscustomobject]@{ model = $models[[string]$_.case_id]; state = $_.state }
    })
    [pscustomobject]@{ run_id = $runId; status = $result; duration_ms = $run.duration_ms; models = $modelResults } |
        ConvertTo-Json -Compress
}
finally {
    if ($bstr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    if ($plainKey) {
        $plainKey = $null
    }
    $secureKey = $null
}
