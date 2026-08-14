[CmdletBinding()]
param(
    [string]$EnvironmentFile,
    [switch]$SkipDns
)

. (Join-Path $PSScriptRoot 'Homologation.Common.ps1')

$root = Get-VitrineFlowRoot
if ([string]::IsNullOrWhiteSpace($EnvironmentFile)) {
    $EnvironmentFile = Join-Path $root '.env.homologation'
}
$EnvironmentFile = [System.IO.Path]::GetFullPath($EnvironmentFile)
$environment = Get-HomologationEnvironment -Path $EnvironmentFile

$requiredValues = @(
    'ADMIN_HOST',
    'PREVIEW_HOST',
    'N8N_HOST',
    'CADDY_ACME_EMAIL',
    'HOMOLOG_SECRETS_DIR',
    'HOMOLOG_BACKUP_DIR',
    'BACKEND_DB_NAME',
    'BACKEND_DB_USER',
    'N8N_DB_NAME',
    'N8N_DB_USER'
)
foreach ($name in $requiredValues) {
    if (-not $environment.ContainsKey($name) -or [string]::IsNullOrWhiteSpace($environment[$name])) {
        throw "Missing required homologation value: $name"
    }
}

$hosts = @($environment.ADMIN_HOST, $environment.PREVIEW_HOST, $environment.N8N_HOST)
if ($hosts | Where-Object { $_ -match '\.example\.(com|net|org)$' }) {
    throw 'Replace all example hostnames before homologation.'
}
if (($hosts | Select-Object -Unique).Count -ne 3) {
    throw 'ADMIN_HOST, PREVIEW_HOST and N8N_HOST must be distinct.'
}
foreach ($hostName in $hosts) {
    if (-not [Uri]::CheckHostName($hostName).Equals([UriHostNameType]::Dns)) {
        throw "Invalid DNS hostname: $hostName"
    }
}

if ($environment.CADDY_ACME_EMAIL -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$' -or
    $environment.CADDY_ACME_EMAIL -eq 'operator@example.com') {
    throw 'CADDY_ACME_EMAIL must be a real operational email address.'
}

Assert-SafeIdentifier -Value $environment.BACKEND_DB_NAME -Name 'BACKEND_DB_NAME'
Assert-SafeIdentifier -Value $environment.BACKEND_DB_USER -Name 'BACKEND_DB_USER'
Assert-SafeIdentifier -Value $environment.N8N_DB_NAME -Name 'N8N_DB_NAME'
Assert-SafeIdentifier -Value $environment.N8N_DB_USER -Name 'N8N_DB_USER'
if ($environment.BACKEND_DB_NAME -eq $environment.N8N_DB_NAME -or
    $environment.BACKEND_DB_USER -eq $environment.N8N_DB_USER) {
    throw 'Backend and n8n must use distinct databases and users.'
}

$secretDirectory = Get-HomologationPath -Value $environment.HOMOLOG_SECRETS_DIR -Root $root
if (-not (Test-Path -LiteralPath $secretDirectory -PathType Container)) {
    throw "Missing secret directory: $secretDirectory"
}
Assert-HomologationSecretPermissions -Path $secretDirectory -Directory
$requiredSecrets = @(
    'postgres_admin_password',
    'backend_db_password',
    'n8n_db_password',
    'admin_password',
    'automation_api_key',
    'cnpj_import_api_key',
    'suppression_hash_key',
    'n8n_encryption_key'
)
$secretHashes = @()
foreach ($name in $requiredSecrets) {
    $path = Join-Path $secretDirectory $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing secret file: $name"
    }
    Assert-HomologationSecretPermissions -Path $path
    $value = (Get-Content -Raw -LiteralPath $path).Trim()
    if ($value.Length -lt 32 -or $value -match 'replace-with|change-me') {
        throw "Secret $name must contain at least 32 non-placeholder characters."
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($value)
    $secretHashes += [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}
if (($secretHashes | Select-Object -Unique).Count -ne $secretHashes.Count) {
    throw 'Every homologation credential must have a distinct value.'
}

if (-not (Test-Path -LiteralPath (Join-Path $secretDirectory 'search_api_key'))) {
    throw 'Missing search_api_key file. It may remain empty while real sources are disabled.'
}
if (-not (Test-Path -LiteralPath (Join-Path $secretDirectory 'google_places_api_key'))) {
    throw 'Missing google_places_api_key file. It may remain empty while Google Places is disabled.'
}
foreach ($secretFile in Get-ChildItem -LiteralPath $secretDirectory -File -Force) {
    Assert-HomologationSecretPermissions -Path $secretFile.FullName
}

Invoke-HomologationCompose -EnvironmentFile $EnvironmentFile -Arguments @('config', '--quiet')
$composeArguments = Get-HomologationComposeArguments -EnvironmentFile $EnvironmentFile
$rendered = (& docker compose @composeArguments config --format json) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) {
    throw 'Could not render the homologation Compose model.'
}
foreach ($service in $rendered.services.PSObject.Properties) {
    $portsProperty = $service.Value.PSObject.Properties['ports']
    if ($service.Name -ne 'gateway' -and $null -ne $portsProperty -and $portsProperty.Value.Count -gt 0) {
        throw "Only gateway may publish host ports; found ports on $($service.Name)."
    }
}

if (-not $SkipDns) {
    foreach ($hostName in $hosts) {
        if (-not [System.Net.Dns]::GetHostAddresses($hostName)) {
            throw "DNS does not resolve: $hostName"
        }
    }
}

Write-Host 'Homologação aprovada no preflight: HTTPS, portas, bancos e segredos estão separados.'
