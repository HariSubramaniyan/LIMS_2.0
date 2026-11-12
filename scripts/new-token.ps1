<#
  Prints a short-lived DEVELOPMENT token for the API. Paste it into the page's development panel or into
  src\Registration.Api\Registration.Api.http. Uses the key stored by dev-setup.ps1.
  Example:  .\scripts\new-token.ps1 -Tenant 2002 -Branch 2002 -User 2002
#>
param(
  [Parameter(Mandatory)] [int] $Tenant,
  [Parameter(Mandatory)] [int] $Branch,
  [Parameter(Mandatory)] [int] $User,
  [int] $Minutes = 30
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$line = dotnet user-secrets list --project src/Registration.Api | Select-String '^Auth:DevSigningKey\s*=\s*(.+)$'
if (-not $line) { throw 'No development key found. Run scripts\dev-setup.ps1 first.' }
$env:REGISTRATION_DEV_SIGNING_KEY = $line.Matches[0].Groups[1].Value.Trim()
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project tools/Registration.DevTokens -- issue --tenant $Tenant --branch $Branch --user $User --minutes $Minutes
