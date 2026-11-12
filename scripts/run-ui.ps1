# Starts the Angular dev server on http://localhost:4200; /api calls are proxied to http://localhost:5080.
Set-Location (Join-Path (Split-Path $PSScriptRoot -Parent) 'web/registration-ui')
npm start
