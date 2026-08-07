Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-VitrineFlowRoot {
    return (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}

function Get-HomologationEnvironment {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Environment file not found: $Path"
    }

    $values = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -match '^\s*#' -or $line -notmatch '=') {
            continue
        }

        $parts = $line.Split('=', 2)
        $values[$parts[0].Trim()] = $parts[1].Trim().Trim('"').Trim("'")
    }

    return $values
}

function Get-HomologationComposeArguments {
    param([Parameter(Mandatory)][string]$EnvironmentFile)

    $root = Get-VitrineFlowRoot
    return @(
        '--env-file', $EnvironmentFile,
        '-f', (Join-Path $root 'docker-compose.homologation.yml')
    )
}

function Invoke-HomologationCompose {
    param(
        [Parameter(Mandatory)][string]$EnvironmentFile,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    $composeArguments = Get-HomologationComposeArguments -EnvironmentFile $EnvironmentFile
    & docker compose @composeArguments @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "docker compose failed with exit code $LASTEXITCODE."
    }
}

function Get-HomologationPath {
    param(
        [Parameter(Mandatory)][string]$Value,
        [Parameter(Mandatory)][string]$Root
    )

    if ([System.IO.Path]::IsPathRooted($Value)) {
        return [System.IO.Path]::GetFullPath($Value)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $Root $Value))
}

function Assert-SafeIdentifier {
    param(
        [Parameter(Mandatory)][string]$Value,
        [Parameter(Mandatory)][string]$Name
    )

    if ($Value -notmatch '^[a-z][a-z0-9_]{0,47}$') {
        throw "$Name must contain only lowercase letters, digits and underscores, starting with a letter."
    }
}
