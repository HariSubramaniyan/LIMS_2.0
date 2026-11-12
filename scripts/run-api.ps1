# Starts the API in Development on http://localhost:5080 (same settings as the Visual Studio profile).
Set-Location (Split-Path $PSScriptRoot -Parent)
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Idempotency__Backend = 'InMemory'
$env:ConnectionStrings__Registration = 'Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=LIMS;Integrated Security=True;Encrypt=False'
dotnet run --project src/Registration.Api --launch-profile Registration.Api
