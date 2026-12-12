#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$GameRoot, [Parameter(Mandatory)][string]$Artifact)
$ErrorActionPreference = 'Stop'
$loader = Join-Path $GameRoot 'MelonLoader/net6'
$interop = Join-Path $GameRoot 'MelonLoader/Il2CppAssemblies'
[Reflection.Assembly]::LoadFrom((Join-Path $loader 'Mono.Cecil.dll')) | Out-Null
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($loader)
$resolver.AddSearchDirectory($interop)
$opts = [Mono.Cecil.ReaderParameters]::new()
$opts.AssemblyResolver = $resolver
$opts.InMemory = $true
$plugin = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $Artifact).Path,$opts)
try {
    # A stripped overload can resolve perfectly yet contain only a throw.
    # Follow managed Unity helper calls as well as the plugin's direct calls.
    $pending = [Collections.Generic.Queue[Mono.Cecil.MemberReference]]::new()
    foreach ($member in $plugin.MainModule.GetMemberReferences()) {
        if ($member.DeclaringType.Scope.Name -match '^(MelonLoader|0Harmony|Il2Cpp|Unity)') {
            $pending.Enqueue($member)
        }
    }
    # Both Wheel and AnimatorHook use reflection for Harmony patching, so those targets
    # do not appear in MemberRefs directly.
    function Add-ReflectedHooks([string]$typeName, [bool]$isStatic, [string[]]$sigs) {
        $typeRef = $plugin.MainModule.GetTypeReferences() |
            Where-Object FullName -eq $typeName | Select-Object -First 1
        if (!$typeRef) { throw "$typeName reference missing" }
        $resolvedType = $typeRef.Resolve()
        if (!$resolvedType) { throw "Failed to resolve $typeName" }
        foreach ($hook in $sigs) {
            $signature = "System.Void $($resolvedType.FullName)::$hook"
            $matchesFound = @($resolvedType.Methods | Where-Object { $_.IsStatic -eq $isStatic -and $_.FullName -ceq $signature })
            if ($matchesFound.Count -ne 1) { throw "Missing or ambiguous hook: $signature" }
            $pending.Enqueue($matchesFound[0])
        }
        return $sigs.Count
    }

    $wheelCount = Add-ReflectedHooks 'Il2CppMoon.Forsaken.GestureScreen' $false @(
        'OnSlotPressed(Il2CppMoon.Forsaken.GestureSlot)',
        'ConfirmSelectedGesture()',
        'OnUpdateActiveScreen(System.Single)',
        'Hide()'
    )
    $animCount = Add-ReflectedHooks 'Il2CppMoon.MoonAnimator' $false @(
        'OnAfterPlayableGraphEvaluated(System.Single)'
    )
    $tickCount = Add-ReflectedHooks 'Il2CppMoon.AnimationControl.UpdateAnimations' $true @(
        'Tick(Il2CppMoon.TheLoop.ViewFrame)'
    )
    Write-Host "Checked $($wheelCount + $animCount + $tickCount) Harmony hook signatures ($wheelCount GestureScreen, $($animCount + $tickCount) native animator)."
    $seen = [Collections.Generic.HashSet[string]]::new()
    $invalid = [Collections.Generic.List[string]]::new()
    while ($pending.Count) {
        $ref = $pending.Dequeue()
        if (!$seen.Add($ref.FullName)) { continue }
        $def = $ref.Resolve()
        if (!$def) { $invalid.Add("Unresolved $($ref.FullName)"); continue }
        if ($def -isnot [Mono.Cecil.MethodDefinition] -or !$def.HasBody) { continue }
        foreach ($op in $def.Body.Instructions) {
            if ($op.OpCode.Code -eq 'Ldstr' -and $op.Operand -match 'unstripping failed') {
                $invalid.Add("Stripped $($def.FullName)")
                break
            }
            if ($op.Operand -is [Mono.Cecil.MethodReference] -and
                $op.Operand.DeclaringType.Scope.Name -like 'UnityEngine*') {
                $pending.Enqueue($op.Operand)
            }
        }
    }
    if ($invalid.Count) { throw ($invalid -join [Environment]::NewLine) }
    Write-Host "Checked $($seen.Count) references including Unity helper calls. No missing or stripped calls found."
} finally {
    $plugin.Dispose()
    $resolver.Dispose()
}
