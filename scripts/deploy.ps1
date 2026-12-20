<#
.SYNOPSIS
    Deploys AI Arena to Azure: infrastructure (infra/main.bicep), then the server and web app.

.DESCRIPTION
    Needs the Azure CLI, signed in (az login), with the subscription selected
    (az account set -s <id>). Creates paid resources: an App Service B1 plan, a PostgreSQL
    Flexible Server B1ms, Key Vault, Application Insights and Log Analytics.

    The PostgreSQL password is asked for when not given; give the same one on every run.
    The Anthropic API key is read from ANTHROPIC_API_KEY when set and stored in Key Vault.
    Players come from infra/roster.json (simulated players only by default: no model cost).

.EXAMPLE
    ./scripts/deploy.ps1 -ResourceGroup rg-ai-arena -AlertEmail me@example.com
.EXAMPLE
    ./scripts/deploy.ps1 -ResourceGroup rg-ai-arena -AlertEmail me@example.com -SkipInfra
#>
param(
    [Parameter(Mandatory)] [string] $ResourceGroup,
    [Parameter(Mandatory)] [string] $AlertEmail,
    [string] $Location = 'francecentral',
    [securestring] $PostgresPassword,
    [int] $AzureMonthlyBudget = 100,
    [switch] $SkipInfra
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) "ai-arena-deploy-$([guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory $work | Out-Null

function Invoke-Checked([scriptblock] $command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE): $command" }
}

try {
    if (-not $SkipInfra) {
        if (-not $PostgresPassword) {
            $PostgresPassword = Read-Host 'PostgreSQL administrator password (16 characters or more)' -AsSecureString
        }
        $plainPassword = [Net.NetworkCredential]::new('', $PostgresPassword).Password
        if ($plainPassword.Length -lt 16) { throw 'The PostgreSQL password needs 16 characters or more.' }

        Write-Host "Resource group $ResourceGroup ($Location)..."
        Invoke-Checked { az group create --name $ResourceGroup --location $Location --output none }

        # Secrets go through a parameters file, deleted at the end, not the command line.
        $parameters = @{
            alertEmail            = @{ value = $AlertEmail }
            azureMonthlyBudget    = @{ value = $AzureMonthlyBudget }
            postgresAdminPassword = @{ value = $plainPassword }
            anthropicApiKey       = @{ value = "$env:ANTHROPIC_API_KEY" }
            roster                = @{ value = @(Get-Content (Join-Path $root 'infra/roster.json') -Raw | ConvertFrom-Json) }
        }
        $parametersFile = Join-Path $work 'parameters.json'
        @{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'; parameters = $parameters } |
            ConvertTo-Json -Depth 10 | Set-Content $parametersFile

        Write-Host 'Infrastructure (a few minutes the first time)...'
        $outputs = az deployment group create --resource-group $ResourceGroup --name ai-arena `
            --template-file (Join-Path $root 'infra/main.bicep') --parameters "@$parametersFile" `
            --query properties.outputs --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'Infrastructure deployment failed.' }
        $site = $outputs.siteName.value
    }
    else {
        $site = az deployment group show --resource-group $ResourceGroup --name ai-arena --query properties.outputs.siteName.value --output tsv
        if (-not $site) { throw "No previous deployment in ${ResourceGroup}: run without -SkipInfra first." }
    }

    Write-Host 'Web app...'
    Push-Location (Join-Path $root 'web')
    try { Invoke-Checked { npm ci }; Invoke-Checked { npm run build } } finally { Pop-Location }

    Write-Host 'Server...'
    $publish = Join-Path $work 'publish'
    Invoke-Checked { dotnet publish (Join-Path $root 'src/AiArena.Server') -c Release -o $publish }
    $package = Join-Path $work 'app.zip'
    Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $package

    Write-Host "Deploying to $site..."
    Invoke-Checked { az webapp deploy --resource-group $ResourceGroup --name $site --src-path $package --type zip --output none }

    $url = "https://$(az webapp show --resource-group $ResourceGroup --name $site --query defaultHostName --output tsv)"
    Write-Host 'Waiting for /health...'
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $health = Invoke-RestMethod "$url/health" -TimeoutSec 20
            if ($health.status -eq 'Healthy') { break }
        }
        catch { }
        Start-Sleep 10
    }
    Write-Host "Health: $($health.status ?? 'no answer')"
    Write-Host "AI Arena: $url"
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
