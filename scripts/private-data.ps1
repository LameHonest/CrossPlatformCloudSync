# Shared by the source and release checks. Fail without echoing matched data.
function Assert-PublicSourcePath {
    param([string]$Name, [regex]$Pattern)
    $blocked = '(^|/)(\.git|\.local|\.vs|artifacts|bin|obj|TestResults|inbox|outbox|backups)/|(^|/)(oauth.*\.json|credentials.*\.json|client_secret.*\.json|token.*\.json|.*secrets\.json|.*service[-_]account.*\.json|\.env.*|GameSync-Codex\.md|\.netrc|\.npmrc|id_rsa|id_ed25519|id_ecdsa)$|\.(db.*|sqlite.*|dpapi|token|der|keystore|p8|key|pfx|p12|pem|jks|kdbx|pubxml|url|lnk|nupkg|log|trx|dll|exe|zip|gz|pdb)$'
    if ($Name -match $blocked -or $Name -match '(^|/)\.\.(/|$)|[\\\x00-\x1F"]' -or $Pattern.IsMatch($Name)) {
        throw 'Private, generated or unsafe path in the public source selection.'
    }
}

function New-PrivateDataPattern {
    param([string]$LocalConfig)
    $values = @(
        '[0-9]{8,}[-a-z0-9_]*\.apps\.googleusercontent\.com'
        'GOCSPX-[a-zA-Z0-9_-]{12,}'
        'AIza[0-9A-Za-z_-]{35}'
        '(?:ya29\.|1//)[a-z0-9_.-]{30,}'
        '(?-i:(?<![a-zA-Z0-9])(?:gh[pousr]_[a-zA-Z0-9_]{30,255}|github_pat_[a-zA-Z0-9_]{50,255})(?![a-zA-Z0-9_]))'
        '(?-i:(?<![A-Z0-9])(?:AKIA|ASIA)[A-Z0-9]{16}(?![A-Z0-9]))'
        '-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----'
        '(?-i:(?<![a-zA-Z0-9_])(?:sk-proj-|sk_live_|rk_live_|xox[baprs]-|glpat-|npm_)[a-zA-Z0-9_-]{20,255}(?![a-zA-Z0-9_]))'
        'eyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{16,}'
        '(?:authorization|proxy-authorization)\s*:\s*(?:bearer|basic)\s+[a-z0-9_+/=.~-]{16,}'
        '(?:password|passwd|api[_-]?key|client[_-]?secret|aws_secret_access_key|access[_-]?token|refresh[_-]?token|accountkey)\s*[:=]\s*["'']?[a-z0-9_+/=.~-]{18,}'
        'https?://[^/\s:@]+:[^/\s@]+@'
        'C:\\Users\\[^\\\x00\r\n]{1,100}\\Desktop\\Projects\\'
        '"(?:client_secret|refresh_token|access_token|private_key)"\s*:\s*"[^"\s]{20,}"'
    )
    if ($LocalConfig -and (Test-Path -LiteralPath $LocalConfig)) {
        try {
            $config = (Get-Content -Raw -LiteralPath $LocalConfig | ConvertFrom-Json -ErrorAction Stop).installed
            if (!$config.client_id -or !$config.client_secret) { throw 'Invalid desktop configuration.' }
            foreach ($item in @($config.client_id, $config.client_secret, $config.project_id)) {
                if (!$item -or $item.Length -lt 6) { continue }
                $values += [regex]::Escape($item)
                $values += [regex]::Escape([uri]::EscapeDataString($item))
                $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($item)).TrimEnd('=')
                $values += [regex]::Escape($encoded)
                $values += [regex]::Escape($encoded.Replace('+','-').Replace('/','_'))
            }
        } catch { throw 'Local configuration could not be checked safely.' }
    }
    return [regex]::new(($values -join '|'), 'IgnoreCase,CultureInvariant,Compiled', [TimeSpan]::FromSeconds(12))
}

function Assert-PublicStream {
    param([IO.Stream]$Stream, [regex]$Pattern, [string]$Label)
    $bytes = [byte[]]::new(1MB)
    $tail = ''
    if ($Pattern.IsMatch($Label)) { throw 'Sensitive data detected in an entry name.' }
    while (($n = $Stream.Read($bytes, 0, $bytes.Length)) -gt 0) {
        # Removing NULs also catches ASCII credentials encoded as UTF-16 in binaries.
        $chunk = $tail + [Text.Encoding]::Latin1.GetString($bytes, 0, $n).Replace([string][char]0, '')
        try { $found = $Pattern.IsMatch($chunk) }
        catch { throw 'Pattern evaluation failed. Inspect the candidate privately.' }
        if ($found) { throw "Sensitive data detected in $Label. No matching content is logged." }
        $tail = $chunk.Substring([Math]::Max(0, $chunk.Length - 1024))
    }
}
