# Compila o Zelo com o compilador incluído no Windows (.NET Framework 4.8).
#   .\compilar.ps1                  cria dist\Zelo.exe
#   .\compilar.ps1 -Testar          compila e corre também os testes
#   .\compilar.ps1 -Instalador      cria também dist\Zelo-Instalador-VERSAO.exe
#   .\compilar.ps1 -Testar -Capturas PASTA   grava imagens de cada página
param([switch]$Testar, [string]$Capturas, [switch]$Instalador)
$ErrorActionPreference = 'Stop'

$raiz = $PSScriptRoot
$net = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $net 'csc.exe'
if (-not (Test-Path $csc)) { throw 'Não foi encontrado o compilador do .NET Framework 4.8.' }

$icone = Join-Path $raiz 'recursos\zelo.ico'
$comum = @('/nologo', '/codepage:65001', '/optimize+', '/warnaserror+', "/lib:$net\WPF",
    '/r:PresentationCore.dll', '/r:PresentationFramework.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll',
    '/r:System.Management.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Core.dll', '/r:System.ServiceProcess.dll', '/r:UIAutomationTypes.dll',
    "/resource:$raiz\src\Janela.xaml,Janela.xaml", "/resource:$icone,zelo.ico",
    "/win32icon:$icone", "/win32manifest:$raiz\src\app.manifest")

New-Item -ItemType Directory -Force "$raiz\dist", "$raiz\obj" | Out-Null
# Com o Zelo aberto, o ficheiro não pode ser substituído, mas pode ser movido.
Remove-Item "$raiz\obj\Zelo-anterior-*.exe" -ErrorAction SilentlyContinue
if (Test-Path "$raiz\dist\Zelo.exe") { Move-Item "$raiz\dist\Zelo.exe" "$raiz\obj\Zelo-anterior-$([Guid]::NewGuid().ToString('N')).exe" }
& $csc $comum /target:winexe "/out:$raiz\dist\Zelo.exe" "$raiz\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'A compilação falhou.' }
Write-Host "Criado: $raiz\dist\Zelo.exe"

if ($Testar) {
    & $csc $comum /target:exe /main:Zelo.Testes "/out:$raiz\obj\Testes.exe" "$raiz\src\*.cs" "$raiz\testes\*.cs" "$raiz\instalador\*.cs"
    if ($LASTEXITCODE -ne 0) { throw 'A compilação dos testes falhou.' }
    if ($Capturas) { & "$raiz\obj\Testes.exe" --capturas $Capturas } else { & "$raiz\obj\Testes.exe" }
    if ($LASTEXITCODE -ne 0) { throw 'Há testes a falhar.' }
}

if ($Instalador) {
    # A versão vem do próprio Zelo, para nunca ficarem diferentes.
    $versao = [Reflection.AssemblyName]::GetAssemblyName("$raiz\dist\Zelo.exe").Version
    $info = "using System.Reflection;`n[assembly: AssemblyTitle(`"Instalador do Zelo`")]`n[assembly: AssemblyProduct(`"Zelo`")]`n[assembly: AssemblyVersion(`"$versao`")]`n[assembly: AssemblyFileVersion(`"$versao`")]`n[assembly: System.Runtime.Versioning.TargetFramework(`".NETFramework,Version=v4.8`")]"
    Set-Content "$raiz\obj\InfoInstalador.cs" $info -Encoding UTF8
    $saida = "$raiz\dist\Zelo-Instalador-$($versao.ToString(3)).exe"
    & $csc /nologo /codepage:65001 /optimize+ /warnaserror+ "/lib:$net\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Core.dll `
        "/resource:$raiz\dist\Zelo.exe,Zelo.exe" "/resource:$icone,zelo.ico" "/win32icon:$icone" "/win32manifest:$raiz\instalador\instalador.manifest" `
        /target:winexe "/out:$saida" "$raiz\instalador\Instalador.cs" "$raiz\obj\InfoInstalador.cs"
    if ($LASTEXITCODE -ne 0) { throw 'A compilação do instalador falhou.' }
    Write-Host "Criado: $saida"
}
