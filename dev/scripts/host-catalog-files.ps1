# 配布する一覧そのものを正本にする。子の実行ファイル・設定・任意のパスはコピーしない。
function Assert-HostCatalogFiles([string]$Payload, [string]$CopyFrom) {
    $catalog = Get-Content -LiteralPath (Join-Path $Payload 'catalog/tools.json') -Raw -ErrorAction Stop | ConvertFrom-Json
    if ($catalog.schemaVersion -ne 2 -or !$catalog.tools.Count) { throw '本体同梱カタログの形式が不正です。' }
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($tool in $catalog.tools) {
        $rel = $tool.definition
        if ($rel -isnot [string] -or $rel -cnotmatch '^tools/[A-Za-z0-9][A-Za-z0-9._-]*/tool\.json$' -or !$paths.Add($rel) -or !$ids.Add($tool.id)) {
            throw "本体同梱カタログの定義パスまたは重複が不正です：$rel"
        }
        $dest = Join-Path $Payload $rel
        if ($CopyFrom) {
            $src = Get-Item -LiteralPath (Join-Path $CopyFrom $rel) -ErrorAction Stop
            foreach ($part in @($src,$src.Directory,$src.Directory.Parent)) {
                if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "子定義のリンクはコピーしません：$rel" }
            }
            if ($src.PSIsContainer -or $src.Length -gt 1MB) { throw "子定義の形式または容量が不正です：$rel" }
            [void][IO.Directory]::CreateDirectory((Split-Path $dest -Parent))
            Copy-Item -LiteralPath $src.FullName -Destination $dest -Force -ErrorAction Stop
        }
        if (!(Test-Path -LiteralPath $dest -PathType Leaf)) { throw "本体の配布物に子定義がありません：$rel" }
        $definition = Get-Content -LiteralPath $dest -Raw -ErrorAction Stop | ConvertFrom-Json
        if ($definition.schemaVersion -ne 1 -or $definition.id -cne $tool.id -or $definition.name -cne $tool.name) { throw "同梱定義の識別が一覧と一致しません：$rel" }
    }
}
