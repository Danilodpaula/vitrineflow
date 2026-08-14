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

function Protect-HomologationSecretDirectory {
    param([Parameter(Mandatory)][string]$Path)

    Set-PrivateFileSystemPermissions -Path $Path -Directory
}

function Protect-HomologationSecretFile {
    param([Parameter(Mandatory)][string]$Path)

    Set-PrivateFileSystemPermissions -Path $Path
}

function Assert-HomologationSecretPermissions {
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Directory
    )

    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Secret paths must not be symbolic links or reparse points: $Path"
    }

    if ($IsWindows) {
        $acl = Get-Acl -LiteralPath $Path
        if (-not $acl.AreAccessRulesProtected) {
            throw "Secret path inherits permissions; restrict it to the current operator: $Path"
        }

        $currentSid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $allowedRules = @($acl.Access | Where-Object {
            $_.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow
        })
        if ($allowedRules.Count -eq 0) {
            throw "Secret path has no explicit access rule for the current operator: $Path"
        }

        foreach ($rule in $allowedRules) {
            $sid = $rule.IdentityReference.Translate(
                [System.Security.Principal.SecurityIdentifier]).Value
            if ($sid -ne $currentSid) {
                throw "Secret path is readable by another Windows identity: $Path"
            }
        }
        return
    }

    $expected = if ($Directory) {
        [System.IO.UnixFileMode]::UserRead -bor
        [System.IO.UnixFileMode]::UserWrite -bor
        [System.IO.UnixFileMode]::UserExecute
    }
    else {
        [System.IO.UnixFileMode]::UserRead -bor
        [System.IO.UnixFileMode]::UserWrite
    }
    $actual = [System.IO.File]::GetUnixFileMode($Path)
    if ($actual -ne $expected) {
        $requiredMode = if ($Directory) { '0700' } else { '0600' }
        throw "Secret path must have Unix mode ${requiredMode}: $Path"
    }
}

function Set-PrivateFileSystemPermissions {
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Directory
    )

    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "Secret paths must not be symbolic links or reparse points: $Path"
    }

    if ($IsWindows) {
        $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
        $acl = if ($Directory) {
            [System.Security.AccessControl.DirectorySecurity]::new()
        }
        else {
            [System.Security.AccessControl.FileSecurity]::new()
        }
        $acl.SetOwner($identity)
        $acl.SetAccessRuleProtection($true, $false)
        $inheritance = if ($Directory) {
            [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
            [System.Security.AccessControl.InheritanceFlags]::ObjectInherit
        }
        else {
            [System.Security.AccessControl.InheritanceFlags]::None
        }
        $rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
            $identity,
            [System.Security.AccessControl.FileSystemRights]::FullControl,
            $inheritance,
            [System.Security.AccessControl.PropagationFlags]::None,
            [System.Security.AccessControl.AccessControlType]::Allow)
        [void]$acl.AddAccessRule($rule)
        Set-Acl -LiteralPath $Path -AclObject $acl
        return
    }

    $mode = if ($Directory) {
        [System.IO.UnixFileMode]::UserRead -bor
        [System.IO.UnixFileMode]::UserWrite -bor
        [System.IO.UnixFileMode]::UserExecute
    }
    else {
        [System.IO.UnixFileMode]::UserRead -bor
        [System.IO.UnixFileMode]::UserWrite
    }
    [System.IO.File]::SetUnixFileMode($Path, $mode)
}
