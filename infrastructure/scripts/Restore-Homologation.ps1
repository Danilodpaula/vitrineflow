[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SetName,
    [Parameter(Mandatory)][switch]$ConfirmDataLoss,
    [string]$EnvironmentFile
)

. (Join-Path $PSScriptRoot 'Homologation.Common.ps1')

if (-not $ConfirmDataLoss) {
    throw 'Restore replaces both homologation databases and three named volumes. Pass -ConfirmDataLoss explicitly.'
}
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

$requiredFiles = @(
    "$SetName-backend.dump",
    "$SetName-n8n.dump",
    "$SetName-n8n-data.tgz",
    "$SetName-data-protection.tgz",
    "$SetName-caddy-data.tgz",
    "$SetName.sha256"
)
foreach ($name in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $backupDirectory $name) -PathType Leaf)) {
        throw "Incomplete backup set; missing $name"
    }
}

$adminUser = $environment.POSTGRES_ADMIN_USER
$backendDatabase = $environment.BACKEND_DB_NAME
$backendUser = $environment.BACKEND_DB_USER
$n8nDatabase = $environment.N8N_DB_NAME
$n8nUser = $environment.N8N_DB_USER
foreach ($pair in @(
    @($adminUser, 'POSTGRES_ADMIN_USER'),
    @($backendDatabase, 'BACKEND_DB_NAME'),
    @($backendUser, 'BACKEND_DB_USER'),
    @($n8nDatabase, 'N8N_DB_NAME'),
    @($n8nUser, 'N8N_DB_USER')
)) {
    Assert-SafeIdentifier -Value $pair[0] -Name $pair[1]
}

Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
    '--profile', 'ops', 'run', '--rm', 'backup-tool', '-c',
    "cd /backups && sha256sum -c $SetName.sha256"
)

$composeArguments = Get-HomologationComposeArguments -EnvironmentFile $EnvironmentFile
$runningServices = @(& docker compose @composeArguments ps --services --filter status=running)
if ($LASTEXITCODE -ne 0) {
    throw 'Could not determine the running homologation services.'
}
$servicesToPause = @('gateway', 'admin-web', 'preview-web', 'backend', 'n8n') |
    Where-Object { $runningServices -contains $_ }
$servicesStopped = $false
try {
    if ($servicesToPause.Count -gt 0) {
        $stopArguments = @('stop') + $servicesToPause
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments $stopArguments
        $servicesStopped = $true
    }

    foreach ($database in @($backendDatabase, $n8nDatabase)) {
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
            'exec', '-T', 'postgres', 'dropdb',
            '--username', $adminUser,
            '--force', '--if-exists',
            $database
        )
    }
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'createdb',
        '--username', $adminUser, '--template', 'template0', '--owner', $backendUser,
        $backendDatabase
    )
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'createdb',
        '--username', $adminUser, '--template', 'template0', '--owner', $n8nUser,
        $n8nDatabase
    )
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'pg_restore',
        '--username', $backendUser, '--dbname', $backendDatabase,
        '--no-owner', '--no-acl', '--exit-on-error', "/backups/$SetName-backend.dump"
    )
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'pg_restore',
        '--username', $n8nUser, '--dbname', $n8nDatabase,
        '--no-owner', '--no-acl', '--exit-on-error', "/backups/$SetName-n8n.dump"
    )

    $volumeRestoreCommand = "find /volumes/n8n -mindepth 1 -maxdepth 1 -exec rm -rf -- {} + && " +
        "tar -xzf /backups/$SetName-n8n-data.tgz -C /volumes/n8n && " +
        "find /volumes/data-protection -mindepth 1 -maxdepth 1 -exec rm -rf -- {} + && " +
        "tar -xzf /backups/$SetName-data-protection.tgz -C /volumes/data-protection && " +
        "find /volumes/caddy -mindepth 1 -maxdepth 1 -exec rm -rf -- {} + && " +
        "tar -xzf /backups/$SetName-caddy-data.tgz -C /volumes/caddy"
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        '--profile', 'ops', 'run', '--rm', 'restore-tool', '-c',
        $volumeRestoreCommand
    )
    Write-Host "Homologação restaurada a partir de $SetName"
}
finally {
    if ($servicesStopped -and $servicesToPause.Count -gt 0) {
        $startArguments = @('up', '-d') + $servicesToPause
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments $startArguments
    }
}
