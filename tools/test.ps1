. "$PSScriptRoot\common.ps1"

Invoke-Checked { dotnet build $Solution -nologo -v q }
Invoke-Checked { dotnet test $Solution --no-build -nologo }
