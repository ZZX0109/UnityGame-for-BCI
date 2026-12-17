param(
    [ValidateSet('Desktop','Android','Verify')][string]$Action='Android',
    [string]$Unity='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if(!(Test-Path "$root/Assets/VirtualHand/Experiments/RehabGloveVR/GloveVrLab.cs")){throw 'Run the repository copy of this script.'}
if(Test-Path "$root/Temp/UnityLockfile"){throw 'Close this Unity project before batch build.'}
if(!(Test-Path $Unity)){throw 'Specify -Unity with the full editor path.'}
$target=if($Action -eq 'Android'){'Android'}else{'Win64'}
$out="$root/BuildOutput/GloveVR"
New-Item -ItemType Directory -Force -Path $out|Out-Null
$files=@('Assets/Resources/PICOProjectSetting.asset','Assets/XR/Settings/OpenXR Package Settings.asset',
 'Assets/XR/XRGeneralSettingsPerBuildTarget.asset','ProjectSettings/ProjectSettings.asset',
 'Packages/manifest.json','Packages/packages-lock.json','ProjectSettings/EditorBuildSettings.asset')
$previous=@{}
foreach($f in $files){$previous[$f]=[IO.File]::ReadAllBytes("$root/$f")}
$log="$out/$Action.log"
try{
    $params="-batchmode -quit -nographics -projectPath `"$root`" -buildTarget $target -executeMethod Neuralife.VirtualHand.GloveVR.GloveVrBuild.$Action -logFile `"$log`""
    $proc=Start-Process -FilePath $Unity -WindowStyle Hidden -ArgumentList $params -Wait -PassThru
    if($proc.ExitCode){throw "Unity failed. Check $log"}
}finally{
    foreach($f in $files){
        $path="$root/$f"
        $before=[Convert]::ToBase64String($previous[$f])
        if($before -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))){
            [IO.File]::WriteAllBytes($path,$previous[$f])
        }
        if($before -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))){throw "Restore failed $f"}
        Write-Output "Verified $f"
    }
}
Select-String -Path $log -Pattern '^VRLAB |^PICO bare-hand test built'|ForEach-Object {$_.Line}
if($Action -eq 'Android'){
    $apk=if($env:NEURALIFE_GRIP_TEST -eq '2'){'NeuralifeGripVR2.apk'}elseif($env:NEURALIFE_GRIP_TEST -eq '1'){'NeuralifeGripVR.apk'}else{'NeuralifeGloveVR.apk'}
    Get-FileHash "$out/$apk" -Algorithm SHA256
}
