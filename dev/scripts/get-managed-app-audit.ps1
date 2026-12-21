# 本体の巡回点検。アプリの起動、停止、設定変更、配布物の実行は行わない。
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/distribution-products.ps1"

function Get-ManagedTestProcessId($ProcessList, [string]$Executable, [datetime]$Before) {
    # 同名、別配置、長時間稼働だけでは試験版とみなさない。引数や利用者のパスは出力しない。
    foreach ($p in $ProcessList) {
        if ($p.Path -and $p.StartTime -and $p.StartTime -lt $Before -and
            [IO.Path]::GetFileName($p.Path) -eq $Executable -and
            $p.Path -match '\\dev\\history\\v[0-9.]+\\logs\\') { $p.Id }
    }
}

function Get-ManagedReleaseProblem($Tool, $Release) {
    $version = $Release.tag_name.Substring(1)
    $files = @($Release.assets | Where-Object { $_.state -ceq 'uploaded' -and $_.size -gt 0 } | ForEach-Object name)
    $name = $Tool.name
    $required = switch ($Tool.id) {
        'shortcut-key-counter' { "$name-v$version-win-x64.zip"; 'SHA256SUMS.txt' }
        'http-selector' { "HttpSelector_$($version)_x64_dev.msix"; 'SHA256SUMS.txt' }
        'md-visualizer' { "MdVisualizer_$($version)_x64.msix"; 'SHA256SUMS.txt' }
        'transcription-server' { Get-ToolInstallerName $name $version Managed; 'SHA256SUMS.txt' }
        default { Get-ToolInstallerName $name $version Managed; "$name-packages.json" }
    }
    foreach ($file in $required) {
        if (@($files | Where-Object { $_ -ceq $file }).Count -ne 1) { "配布物の欠落・重複・未完了 $file" }
    }
}

function Get-ManagedAppResult($Tool, $Repo, $Index, $Withdrawals, $ProcessList, [datetime]$Before) {
    $problems = [Collections.Generic.List[string]]::new()
    $latest = $null
    $tag = $null
    $head = $Repo.defaultBranchRef.target.oid
    $listed = $Tool.id -eq 'script-sync'
    if (!$Repo -or !$head -or !$Repo.releases -or !$Repo.issues -or !$Repo.pullRequests) {
        $problems.Add('GitHubの取得不完全')
    } else {
        if ($Repo.releases.pageInfo.hasNextPage) { $problems.Add('公開履歴が100件を超えたため要確認') }
        $excluded = @($Withdrawals | Where-Object repository -eq $Repo.name | ForEach-Object tag)
        $published = @($Repo.releases.nodes | Where-Object {
            !$_.isDraft -and $_.tagName -cnotin $excluded -and $_.tagName -cmatch '^v\d+\.\d+\.\d+(\.\d+)?$' -and
            [version]::TryParse($_.tagName.Substring(1), [ref]$null)
        })
        $published = @($published | Sort-Object { [version]$_.tagName.Substring(1) } -Descending)
        $latest = $published | Select-Object -First 1
        $tag = $latest.tagName
        if (!$latest) { $problems.Add('対象となる公開タグなし') }
        elseif (!$listed) {
            if (!$Tool.repositoryUrl) { $problems.Add('公開済み・本体の配布一覧に未登録') }
            elseif ($Tool.distributionStatus -ne 'published' -and !$Tool.msix -and $Tool.id -notin 'transcription-server','shortcut-key-counter') {
                $problems.Add('公開済み・定義は未公開')
            }
            if ($Tool.version -and [version]$Tool.version -gt [version]$tag.Substring(1)) { $problems.Add('配布定義が公開版より新しい') }
            # 開発中の次版と配布中の版を混同しない。専用形式はそれぞれの検査で扱う。
            if ($Repo.definition.text -and $Tool.distributionStatus -eq 'published' -and !$Tool.msix) {
                $definition = $Repo.definition.text | ConvertFrom-Json
                if ($definition.version -ceq $tag.Substring(1) -and
                    ($definition.id -cne $Tool.id -or $definition.appId -cne $Tool.appId -or
                     $definition.installedExecutable -ine $Tool.installedExecutable -or $definition.distributionStatus -ne 'published')) {
                    $problems.Add('同じ版の子の製品定義と管理用の配布設定が不一致')
                }
            }
            $indexed = @($Index.repositories | Where-Object name -eq $Repo.name)
            if ($indexed.Count -ne 1 -or !$indexed[0].available) { $problems.Add('公開索引なし・取得失敗') }
            else {
                # 両チャンネルの最新を索引と比較。旧通常版には現在の配布形式を強制しない。
                foreach ($preview in $true,$false) {
                    $current = $published | Where-Object isPrerelease -eq $preview | Select-Object -First 1
                    if (!$current) { continue }
                    $match = @($indexed[0].releases | Where-Object {
                        !$_.draft -and $_.tag_name -ceq $current.tagName -and $_.prerelease -eq $preview
                    })
                    if ($match.Count -ne 1) { $problems.Add("公開索引に未反映 $($current.tagName)") }
                    elseif ($current.tagName -ceq $tag -and $Tool.repositoryUrl) {
                        foreach ($issue in (Get-ManagedReleaseProblem $Tool $match[0])) { $problems.Add($issue) }
                    }
                }
            }
        }
        if ($latest -and !$latest.tagCommit.oid) { $problems.Add('タグのコミットを確認できない') }
    }
    $exe = if ($Tool.installedExecutable) { $Tool.installedExecutable } else { "$($Tool.name).exe" }
    [pscustomobject]@{
        Name = $Tool.name
        Repository = $Repo.name
        Tag = $tag
        # 差分の有無だけを示す。文書だけの変更や分岐を未公開修正と断定しない。
        Compare = if ($head -and $latest.tagCommit.oid -and $head -ne $latest.tagCommit.oid) {
            "https://github.com/KotorinChunChun/$($Repo.name)/compare/$tag...$head"
        }
        OpenPR = $Repo.pullRequests.totalCount
        OpenIssue = $Repo.issues.totalCount
        TestPid = @(Get-ManagedTestProcessId $ProcessList $exe $Before)
        Problems = $problems.ToArray()
    }
}

function Get-ManagedAudit {
    $root = Split-Path (Split-Path $PSScriptRoot)
    $catalog = (Get-Content "$root/catalog/tools.json" -Raw | ConvertFrom-Json).tools
    $public = @{}
    foreach ($file in 'tools','withdrawn-releases','release-index') {
        $branch = if ($file -eq 'release-index') { 'release-index' } else { 'main' }
        $data = gh api "repos/KotorinChunChun/KotorinToys/contents/config/$file.json?ref=$branch" -H 'Accept: application/vnd.github.raw+json'
        if ($LASTEXITCODE) { throw "取得失敗 $file" }
        $public[$file] = ($data -join [Environment]::NewLine) | ConvertFrom-Json
        if ($public[$file].schemaVersion -ne 1) { throw "形式不一致 $file" }
    }
    $products = @{}
    foreach ($tool in $public.tools.tools) {
        if ($tool.repositoryUrl -cnotmatch '^https://github\.com/KotorinChunChun/([A-Za-z0-9][A-Za-z0-9._-]{0,99})$') {
            throw "配布元を確認できません $($tool.id)"
        }
        if ($products.ContainsKey($Matches[1])) { throw "配布先が重複しています $($tool.id)" }
        $products[$Matches[1]] = $tool
    }
    foreach ($entry in $catalog) {
        if ($entry.id -in $public.tools.tools.id) { continue }
        if ($entry.definition -cnotmatch '^(tools/[A-Za-z0-9._-]+)/tool\.json$') { throw '開発定義の参照先が不正です。' }
        $url = git config -f "$root/.gitmodules" --get "submodule.$($Matches[1]).url"
        if ($LASTEXITCODE -or $url -cnotmatch '^https://github\.com/KotorinChunChun/([A-Za-z0-9][A-Za-z0-9._-]{0,99})\.git$') {
            throw "取得元不明 $($entry.id)"
        }
        if ($products.ContainsKey($Matches[1])) { throw "登録IDが一致しません $($entry.id)" }
        $products[$Matches[1]] = $entry
    }
    if (!$products.Count -or !$public['release-index'].repositories) { throw '対象か公開索引が空です。' }
    $names = @($products.Keys | Sort-Object)
    # 既定ブランチ・タグ・未解決件数は製品別のAPI呼び出しを避け、一括で取得する。
    $parts = for ($i = 0; $i -lt $names.Count; $i++) {
        'r'+$i+':repository(owner:"KotorinChunChun",name:"'+$names[$i]+'"){
            name defaultBranchRef{target{oid}} definition:object(expression:"HEAD:tool.json"){...on Blob{text}}
            issues(states:OPEN){totalCount} pullRequests(states:OPEN){totalCount}
            releases(first:100,orderBy:{field:CREATED_AT,direction:DESC}){
                pageInfo{hasNextPage} nodes{tagName isDraft isPrerelease tagCommit{oid}}
            }}'
    }
    $response = gh api graphql -f ('query=query{'+($parts -join ' ')+'}')
    $result = ($response -join [Environment]::NewLine) | ConvertFrom-Json
    if (!$result.data) { throw 'GitHubの応答を確認できません。' }
    if ($result.errors) { Write-Warning 'GitHubの取得に失敗した項目があります。個別の結果を再確認してください。' }
    $before = (Get-Date).AddHours(-1)
    $processNames = @($products.Values | ForEach-Object {
        if ($_.installedExecutable) { [IO.Path]::GetFileNameWithoutExtension($_.installedExecutable) } else { $_.name }
    })
    $processes = @(Get-Process | Where-Object ProcessName -in $processNames)
    for ($i = 0; $i -lt $names.Count; $i++) {
        $item = $products[$names[$i]]
        try {
            Get-ManagedAppResult $item $result.data."r$i" $public['release-index'] $public['withdrawn-releases'].releases $processes $before
        } catch {
            [pscustomobject]@{ Name=$item.name; Repository=$names[$i]; Problems=@('版・配布情報を照合できません') }
        }
    }
}

if ($MyInvocation.InvocationName -ne '.') { Get-ManagedAudit }
