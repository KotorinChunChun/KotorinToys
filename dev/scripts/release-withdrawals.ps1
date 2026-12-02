# 一度公開して取り下げたタグと、その公開区分を配布索引へ残す。
function Read-ReleaseWithdrawals([string]$Path) {
    $data = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if ($data.schemaVersion -ne 1 -or $data.releases -isnot [array]) { throw '取り下げ台帳の形式が不正です。' }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $data.releases) {
        $version = $null
        if ($entry.repository -isnot [string] -or $entry.repository -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z' -or
            $entry.tag -isnot [string] -or $entry.tag -cnotmatch '\Av(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2,3}\z' -or
            ![version]::TryParse($entry.tag.Substring(1), [ref]$version) -or $entry.prerelease -isnot [bool] -or
            !$seen.Add("$($entry.repository)/$($entry.tag)")) {
            throw '取り下げタグ・リポジトリ・公開区分が不正、または重複しています。'
        }
        $entry
    }
}
