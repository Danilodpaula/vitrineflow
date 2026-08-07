[CmdletBinding()]
param(
    [string]$EnvironmentFile
)

. (Join-Path $PSScriptRoot 'Homologation.Common.ps1')

$root = Get-VitrineFlowRoot
if ([string]::IsNullOrWhiteSpace($EnvironmentFile)) {
    $EnvironmentFile = Join-Path $root '.env.homologation'
}
$EnvironmentFile = [System.IO.Path]::GetFullPath($EnvironmentFile)
$environment = Get-HomologationEnvironment -Path $EnvironmentFile
$backupDirectory = Get-HomologationPath -Value $environment.HOMOLOG_BACKUP_DIR -Root $root
if (-not (Test-Path -LiteralPath $backupDirectory)) {
    New-Item -ItemType Directory -Path $backupDirectory | Out-Null
}

$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$prefix = "vitrineflow-$stamp"
$adminUser = $environment.POSTGRES_ADMIN_USER
$backendDatabase = $environment.BACKEND_DB_NAME
$n8nDatabase = $environment.N8N_DB_NAME
Assert-SafeIdentifier -Value $adminUser -Name 'POSTGRES_ADMIN_USER'
Assert-SafeIdentifier -Value $backendDatabase -Name 'BACKEND_DB_NAME'
Assert-SafeIdentifier -Value $n8nDatabase -Name 'N8N_DB_NAME'

$composeArguments = Get-HomologationComposeArguments -EnvironmentFile $EnvironmentFile
$runningServices = @(& docker compose @composeArguments ps --services --filter status=running)
if ($LASTEXITCODE -ne 0) {
    throw 'Could not determine the running homologation services.'
}
$servicesToPause = @('gateway', 'backend', 'n8n') | Where-Object { $runningServices -contains $_ }
$servicesStopped = $false
try {
    if ($servicesToPause.Count -gt 0) {
        $stopArguments = @('stop') + $servicesToPause
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments $stopArguments
        $servicesStopped = $true
    }

    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'pg_dump',
        '--username', $adminUser,
        '--dbname', $backendDatabase,
        '--format', 'custom',
        '--no-owner', '--no-acl',
        '--file', "/backups/$prefix-backend.dump"
    )
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        'exec', '-T', 'postgres', 'pg_dump',
        '--username', $adminUser,
        '--dbname', $n8nDatabase,
        '--format', 'custom',
        '--no-owner', '--no-acl',
        '--file', "/backups/$prefix-n8n.dump"
    )

    $archiveCommand = "tar -czf /backups/$prefix-n8n-data.tgz -C /volumes/n8n . && " +
        "tar -czf /backups/$prefix-data-protection.tgz -C /volumes/data-protection . && " +
        "tar -czf /backups/$prefix-caddy-data.tgz -C /volumes/caddy ."
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        '--profile', 'ops', 'run', '--rm', 'backup-tool', '-c',
        $archiveCommand
    )
    $checksumCommand = "cd /backups && sha256sum $prefix-backend.dump $prefix-n8n.dump " +
        "$prefix-n8n-data.tgz $prefix-data-protection.tgz $prefix-caddy-data.tgz > $prefix.sha256"
    Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @(
        '--profile', 'ops', 'run', '--rm', 'backup-tool', '-c',
        $checksumCommand
    )

    $manifest = [ordered]@{
        formatVersion = 1
        setName = $prefix
        createdAtUtc = [DateTime]::UtcNow.ToString('o')
        databases = @($backendDatabase, $n8nDatabase)
        includes = @('n8n-data', 'backend-data-protection', 'caddy-data')
        sensitive = $true
        restoreCheck = "Run Test-HomologationRestore.ps1 -SetName $prefix"
    }
    $manifestPath = Join-Path $backupDirectory "$prefix.json"
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM

    Write-Host "Backup consistente criado: $prefix"
    Write-Host 'O conjunto contém chaves e dados reais; mantenha-o criptografado e fora do servidor.'
}
finally {
    if ($servicesStopped -and $servicesToPause.Count -gt 0) {
        $startArguments = @('up', '-d') + $servicesToPause
        Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments $startArguments
    }
}
