[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Destination,
    [switch]$Force
)

. (Join-Path $PSScriptRoot 'Homologation.Common.ps1')

$root = Get-VitrineFlowRoot
if ([string]::IsNullOrWhiteSpace($Destination)) {
    $Destination = Join-Path $root 'secrets\homologation'
}
$Destination = [System.IO.Path]::GetFullPath($Destination)

if (-not (Test-Path -LiteralPath $Destination)) {
    New-Item -ItemType Directory -Path $Destination | Out-Null
}
Protect-HomologationSecretDirectory -Path $Destination

$randomSecrets = @(
    'postgres_admin_password',
    'backend_db_password',
    'n8n_db_password',
    'admin_password',
    'automation_api_key',
    'cnpj_import_api_key',
    'suppression_hash_key',
    'n8n_encryption_key'
)

foreach ($name in $randomSecrets) {
    $path = Join-Path $Destination $name
    if ((Test-Path -LiteralPath $path) -and -not $Force) {
        Protect-HomologationSecretFile -Path $path
        Write-Host "Preservado: $name"
        continue
    }

    if ($PSCmdlet.ShouldProcess($path, 'Create cryptographically random secret')) {
        $value = [Convert]::ToBase64String(
            [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
        Set-Content -LiteralPath $path -Value $value -NoNewline -Encoding utf8NoBOM
        Protect-HomologationSecretFile -Path $path
        Write-Host "Criado: $name"
    }
}

$searchPath = Join-Path $Destination 'search_api_key'
if (-not (Test-Path -LiteralPath $searchPath)) {
    Set-Content -LiteralPath $searchPath -Value '' -NoNewline -Encoding utf8NoBOM
    Write-Host 'Criado vazio: search_api_key (preencha somente após contratar o provedor)'
}
Protect-HomologationSecretFile -Path $searchPath

$googlePlacesPath = Join-Path $Destination 'google_places_api_key'
if (-not (Test-Path -LiteralPath $googlePlacesPath)) {
    Set-Content -LiteralPath $googlePlacesPath -Value '' -NoNewline -Encoding utf8NoBOM
    Write-Host 'Criado vazio: google_places_api_key (preencha somente após contratar e habilitar a API)'
}
Protect-HomologationSecretFile -Path $googlePlacesPath

Write-Host "Segredos separados em: $Destination"
Write-Host 'Permissões privadas aplicadas (0700/0600 no Unix; ACL exclusiva do operador no Windows).'
Write-Host 'Mantenha uma cópia criptografada fora do servidor.'
