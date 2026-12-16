#Requires -Version 7.0
# T-204: validate cross-line knowledge base, wikis, READMEs, relative links, GitHub anchors,
# privacy hygiene, and main-line plugin/version coverage without touching the game or vendor/.
$ErrorActionPreference = 'Stop'
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path

function Remove-CodeBlocks([string]$text) {
    # Track opening fence char (` or ~) and length so nested fences do not prematurely close.
    $lines = $text -split "`r?`n"
    $out = [Collections.Generic.List[string]]::new()
    $fenceChar = $null
    $fenceLen = 0
    foreach ($line in $lines) {
        if (-not $fenceChar) {
            if ($line -match '^\s{0,3}(`{3,}|~{3,})') {
                $fenceChar = $matches[1][0]
                $fenceLen = $matches[1].Length
                continue
            }
            $out.Add($line)
        } else {
            if ($line -match ('^\s{0,3}' + [regex]::Escape([string]$fenceChar) + '{' + $fenceLen + ',}\s*$')) {
                $fenceChar = $null
                $fenceLen = 0
            }
        }
    }
    $out -join "`n"
}

function ConvertTo-GitHubHeadingSlug([string]$heading) {
    $s = $heading -replace '\[([^\]]+)\]\([^)]+\)', '$1'
    $s = $s -replace '[`*_~]', ''
    $s = $s.Trim().ToLowerInvariant()
    $sb = [Text.StringBuilder]::new()
    foreach ($ch in $s.EnumerateRunes()) {
        $cat = [Text.Rune]::GetUnicodeCategory($ch)
        $str = $ch.ToString()
        if ($str -eq ' ') {
            [void]$sb.Append('-')
        } elseif ($str -eq '-' -or $str -eq '_' -or
            $cat -eq [Globalization.UnicodeCategory]::LowercaseLetter -or
            $cat -eq [Globalization.UnicodeCategory]::UppercaseLetter -or
            $cat -eq [Globalization.UnicodeCategory]::TitlecaseLetter -or
            $cat -eq [Globalization.UnicodeCategory]::ModifierLetter -or
            $cat -eq [Globalization.UnicodeCategory]::OtherLetter -or
            $cat -eq [Globalization.UnicodeCategory]::DecimalDigitNumber) {
            [void]$sb.Append($str)
        }
    }
    $sb.ToString()
}

function Get-MarkdownAnchors([string]$filePath) {
    $raw = Get-Content -LiteralPath $filePath -Raw -Encoding UTF8
    $clean = Remove-CodeBlocks $raw
    $anchors = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $counts = @{}
    foreach ($line in ($clean -split "`n")) {
        if ($line -match '^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$') {
            $slug = ConvertTo-GitHubHeadingSlug $matches[1]
            if ($slug) {
                if ($counts.ContainsKey($slug)) {
                    $counts[$slug]++
                    [void]$anchors.Add("$slug-$($counts[$slug])")
                } else {
                    $counts[$slug] = 0
                    [void]$anchors.Add($slug)
                }
            }
        }
        foreach ($m in [regex]::Matches($line, '<a\s+(?:id|name)\s*=\s*["'']([^"'']+)["'']')) {
            [void]$anchors.Add($m.Groups[1].Value)
        }
    }
    $anchors
}

$docFiles = [Collections.Generic.List[string]]::new()
foreach ($rel in @('README.md', 'README.zh-CN.md', 'AGENTS.md', 'docs/WORKFLOW-TOOLS.md', 'docs/tickets/T-204.md')) {
    $full = Join-Path $repoRoot $rel
    Assert (Test-Path -LiteralPath $full -PathType Leaf) "required doc exists: $rel"
    $docFiles.Add($full)
}
foreach ($dir in @('docs/kb', 'docs/wiki')) {
    $dirPath = Join-Path $repoRoot $dir
    Assert (Test-Path -LiteralPath $dirPath -PathType Container) "required directory exists: $dir"
    foreach ($f in (Get-ChildItem -LiteralPath $dirPath -Recurse -Filter '*.md' -File | Sort-Object FullName)) {
        $docFiles.Add($f.FullName)
    }
}

$expectedKb = @(
    'README.md',
    'il2cpp-and-hooks.md',
    'quantum-and-assets.md',
    'coop-and-saves.md',
    'boss-and-trials.md',
    'weapons-projectiles-and-studio.md',
    'maintenance-and-drift.md'
)
$kbDir = Join-Path $repoRoot 'docs/kb'
$kbReadme = Get-Content -LiteralPath (Join-Path $kbDir 'README.md') -Raw -Encoding UTF8
foreach ($name in $expectedKb) {
    $p = Join-Path $kbDir $name
    Assert (Test-Path -LiteralPath $p -PathType Leaf) "KB topic exists: docs/kb/$name"
}
foreach ($kbFile in (Get-ChildItem -LiteralPath $kbDir -Recurse -Filter '*.md' -File | Sort-Object FullName)) {
    $relKb = [IO.Path]::GetRelativePath($kbDir, $kbFile.FullName).Replace('\', '/')
    if ($relKb -ne 'README.md') {
        Assert ($kbReadme.Contains("($relKb)")) "docs/kb/README.md links to $relKb"
    }
}

# Build privacy patterns dynamically so this test script does not emit self-matching literals.
$privacyPatterns = @(
    ('[A-Za-z]:[' + '\\/' + ']Users[' + '\\/' + ']'),
    ('\b' + '7656119' + '\d{10}\b'),
    ('(?<!noreply)@' + '(?!users\.noreply\.github\.com)[\w-]+\.[a-z]{2,}')
)

$anchorCache = @{}
foreach ($file in $docFiles) {
    $relFile = [IO.Path]::GetRelativePath($repoRoot, $file).Replace('\', '/')
    $raw = Get-Content -LiteralPath $file -Raw -Encoding UTF8
    foreach ($pat in $privacyPatterns) {
        Assert (-not ($raw -match $pat)) "no privacy hit in $relFile for pattern $pat"
    }

    $clean = Remove-CodeBlocks $raw
    # Strip inline code spans before scanning markdown links.
    $noInlineCode = [regex]::Replace($clean, '`[^`\r\n]+`', '')
    $dir = Split-Path -Parent $file
    foreach ($m in [regex]::Matches($noInlineCode, '!?\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)')) {
        $target = $m.Groups[1].Value
        if ($target -match '^(https?://|mailto:|file://)') { continue }

        $pathPart = $target
        $fragment = $null
        $hashIdx = $target.IndexOf('#')
        if ($hashIdx -ge 0) {
            $pathPart = $target.Substring(0, $hashIdx)
            $fragment = $target.Substring($hashIdx + 1)
            Assert (-not [string]::IsNullOrEmpty($fragment)) "$relFile -> non-empty anchor fragment in link: $target"
        }

        if ([string]::IsNullOrEmpty($pathPart)) {
            $resolved = $file
        } else {
            $resolved = [IO.Path]::GetFullPath((Join-Path $dir $pathPart))
            Assert (Test-Path -LiteralPath $resolved) "$relFile -> relative link exists: $target"
        }

        if ($null -ne $fragment -and (Test-Path -LiteralPath $resolved -PathType Leaf) -and $resolved.EndsWith('.md', [StringComparison]::OrdinalIgnoreCase)) {
            if (-not $anchorCache.ContainsKey($resolved)) {
                $anchorCache[$resolved] = Get-MarkdownAnchors $resolved
            }
            $decoded = [Uri]::UnescapeDataString($fragment)
            Assert ($anchorCache[$resolved].Contains($fragment) -or $anchorCache[$resolved].Contains($decoded)) "$relFile -> anchor exists in target: $target"
        }
    }
}

$publicWiki = Get-Content -LiteralPath (Join-Path $repoRoot 'docs/wiki/public-line.md') -Raw -Encoding UTF8
$readmeEn = Get-Content -LiteralPath (Join-Path $repoRoot 'README.md') -Raw -Encoding UTF8
$readmeZh = Get-Content -LiteralPath (Join-Path $repoRoot 'README.zh-CN.md') -Raw -Encoding UTF8
$srcRoot = Join-Path $repoRoot 'src'
$pluginProjects = Get-ChildItem -LiteralPath $srcRoot -Recurse -Filter '*.csproj' -File |
    Where-Object { $_.DirectoryName -notmatch '[/\\](Shared|bin|obj)([/\\]|$)' }
Assert ($pluginProjects.Count -ge 1) 'at least one plugin csproj found under src/'
foreach ($proj in $pluginProjects) {
    $xml = [xml](Get-Content -LiteralPath $proj.FullName -Raw -Encoding UTF8)
    $asm = $xml.Project.PropertyGroup.AssemblyName | Where-Object { $_ } | Select-Object -First 1
    if (-not $asm) { $asm = [IO.Path]::GetFileNameWithoutExtension($proj.Name) }
    $ver = $xml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    Assert ($publicWiki.Contains("$asm.dll")) "docs/wiki/public-line.md covers $asm.dll"
    Assert ($readmeEn.Contains("$asm.dll")) "README.md covers $asm.dll"
    Assert ($readmeZh.Contains("$asm.dll")) "README.zh-CN.md covers $asm.dll"
    if ($ver) {
        $verPattern = [regex]::Escape("$asm.dll") + '[^\r\n]*\|\s*' + [regex]::Escape($ver)
        Assert ($publicWiki -match $verPattern) "docs/wiki/public-line.md table matches $asm.dll version $ver"
    }
}

"PASS: NrfwKnowledgeBase.Tests ($script:passed assertions)"
