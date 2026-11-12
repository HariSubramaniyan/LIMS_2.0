<#
  One-time setup for debugging on your machine. Run from the repository root:  .\scripts\dev-setup.ps1
  - checks the .NET 10 SDK
  - creates a random development signing key and stores it in your user secrets (outside the repository)
  - restores NuGet and npm packages
  Nothing here touches the database. The key is never printed or written to a file in the repository.
#>
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$sdk = (dotnet --version)
if (-not $sdk.StartsWith('10.')) { throw "Need the .NET 10 SDK; found $sdk. See global.json." }
Write-Host "SDK $sdk"

$existing = dotnet user-secrets list --project src/Registration.Api | Select-String '^Auth:DevSigningKey'
if ($existing) {
  Write-Host 'A development signing key is already in your user secrets: leaving it unchanged.'
} else {
  $key = (dotnet run --project tools/Registration.DevTokens -- new-key | Select-Object -Last 1).Trim()
  dotnet user-secrets set 'Auth:DevSigningKey' $key --project src/Registration.Api | Out-Null
  Write-Host 'Stored a new development signing key in your user secrets.'
}

dotnet restore LIMS.Registration.sln
Push-Location web/registration-ui
npm install
Pop-Location
Write-Host "`nDone. Next: scripts\run-api.ps1, scripts\new-token.ps1, scripts\run-ui.ps1 (or press F5 in Visual Studio / VS Code)."
