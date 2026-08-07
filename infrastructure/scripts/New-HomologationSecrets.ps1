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

$randomSecrets = @(
    'postgres_admin_password',
    'backend_db_password',
    'n8n_db_password',
    'admin_password',
    'automation_api_key',
    'n8n_encryption_key'
)

foreach ($name in $randomSecrets) {
    $path = Join-Path $Destination $name
    if ((Test-Path -LiteralPath $path) -and -not $Force) {
        Write-Host "Preservado: $name"
        continue
    }

    if ($PSCmdlet.ShouldProcess($path, 'Create cryptographically random secret')) {
        $value = [Convert]::ToBase64String(
            [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
        Set-Content -LiteralPath $path -Value $value -NoNewline -Encoding utf8NoBOM
        Write-Host "Criado: $name"
    }
}

$searchPath = Join-Path $Destination 'search_api_key'
if (-not (Test-Path -LiteralPath $searchPath)) {
    Set-Content -LiteralPath $searchPath -Value '' -NoNewline -Encoding utf8NoBOM
    Write-Host 'Criado vazio: search_api_key (preencha somente após contratar o provedor)'
}

Write-Host "Segredos separados em: $Destination"
Write-Host 'Restrinja a leitura dessa pasta ao operador e mantenha uma cópia criptografada fora do servidor.'
