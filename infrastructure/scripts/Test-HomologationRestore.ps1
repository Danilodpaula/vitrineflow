[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SetName,
    [ValidateSet('backend', 'n8n')][string]$Database = 'backend',
    [string]$EnvironmentFile,
    [switch]$KeepDatabase
)

. (Join-Path $PSScriptRoot 'Homologation.Common.ps1')

if ($SetName -notmatch '^vitrineflow-\d{8}T\d{6}Z$') {
    throw 'SetName must match vitrineflow-yyyyMMddTHHmmssZ.'
}

$root = Get-VitrineFlowRoot
if ([string]::IsNullOrWhiteSpace($EnvironmentFile)) {
    $EnvironmentFile = Join-Path $root '.env.homologation'
}
$EnvironmentFile = [System.IO.Path]::GetFullPath($EnvironmentFile)
$environment = Get-HomologationEnvironment -Path $EnvironmentFile
$backupDirectory = Get-HomologationPath -Value $environment.HOMOLOG_BACKUP_DIR -Root $root
$archiveName = "$SetName-$Database.dump"
$archivePath = Join-Path $backupDirectory $archiveName
if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
    throw "Backup archive not found: $archiveName"
}

$adminUser = $environment.POSTGRES_ADMIN_USER
Assert-SafeIdentifier -Value $adminUser -Name 'POSTGRES_ADMIN_USER'
$targetDatabase = "vf_restore_${Database}_$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))"
Assert-SafeIdentifier -Value $targetDatabase -Name 'restore database'
$created = $false

try {
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        '--profile', 'ops', 'run', '--rm', 'backup-tool', '-c',
        "cd /backups && sha256sum -c $SetName.sha256"
    )
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'createdb',
        '--username', $adminUser,
        '--template', 'template0',
        $targetDatabase
    )
    $created = $true
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'pg_restore',
        '--username', $adminUser,
        '--dbname', $targetDatabase,
        '--no-owner', '--no-acl', '--exit-on-error',
        "/backups/$archiveName"
    )

    $validationQuery = if ($Database -eq 'backend') {
        "SELECT count(*) FROM schema_migrations;"
    } else {
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public';"
    }
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'psql',
        '--username', $adminUser,
        '--dbname', $targetDatabase,
        '--set', 'ON_ERROR_STOP=1',
        '--command', $validationQuery
    )
    Write-Host "Restore verificado em banco descartável: $targetDatabase"
}
finally {
    if ($created -and -not $KeepDatabase) {
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
            'exec', '-T', 'postgres', 'dropdb',
            '--username', $adminUser,
            '--force', '--if-exists',
            $targetDatabase
        )
    }
}
