# Runs the .NET tests and the Angular tests. Neither touches the database.
Set-Location (Split-Path $PSScriptRoot -Parent)
dotnet test LIMS.Registration.sln
Push-Location web/registration-ui
npm test -- --watch=false
Pop-Location
