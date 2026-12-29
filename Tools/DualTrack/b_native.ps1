# Read only the two numerical models in the locally built managed assembly.
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Evidence)
$ErrorActionPreference='Stop'
$path=Join-Path $Package 'Neuralife_Data/Managed/Neuralife.R6.dll'
$null=New-Item -ItemType Directory -Path $Evidence
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $path).Path)
if($assembly.GetName().Name -ne 'Neuralife.R6'){throw 'wrong assembly'}
(Get-FileHash -LiteralPath $path).Hash|Set-Content "$Evidence/assembly.sha256"
$single=foreach($mode in 'None','Fixed','Need','Bounded'){
    $x=[Neuralife.R6.VirtualElbow]::new()
    $x.Angle=.52
    for($i=0;$i -lt 360;$i++){
        $user=if($mode -eq 'None'){0.0}else{.27*[math]::Sin(.027*$i)}
        $x.Step(.8,$user,$mode,$true)
        [pscustomobject]@{mode=$mode;step=$i;input=$user;q=$x.Angle;velocity=$x.Speed;aid=$x.Aid;positive=$x.Positive;negative=$x.Negative;stop=$x.Stopped}
    }
}
$single|Export-Csv -NoTypeInformation "$Evidence/elbow.csv"
$both=foreach($mode in 'None','Fixed','Need','Bounded','Trim'){
    foreach($height in 0,1,2){
        $y=[Neuralife.R6.CoupledReach]::new($mode,$height,.88,1,.003,3,.4)
        for($i=0;$i -lt 360;$i++){
            $y.Step($true,0,$false,0)
            [pscustomobject]@{mode=$mode;height=$height;step=$i;shoulder=$y.Shoulder;elbow=$y.Elbow;aid1=$y.ShoulderAid;aid2=$y.ElbowAid;positive=$y.Positive;negative=$y.Negative;mm=$y.ErrorMm;reached=$y.Reached;stop=$y.Reason}
            if($y.Stopped){break}
        }
    }
}
$both|Export-Csv -NoTypeInformation "$Evidence/arm.csv"
Write-Output "Elbow $($single.Count) Arm $($both.Count)"
