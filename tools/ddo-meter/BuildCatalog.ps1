# Refresh the small lookup used by the offline XML writer from the site's data.
$ErrorActionPreference='Stop'
$data=Join-Path $PSScriptRoot '../../public/data'
$classes=[ordered]@{}
$races=@()
$past=[ordered]@{}
foreach($folder in 'Classes','Races'){
    foreach($file in Get-ChildItem (Join-Path $data $folder) -Filter '*.xml' | Sort-Object Name){
        [xml]$doc=Get-Content $file.FullName -Raw -Encoding utf8
        foreach($class in $doc.SelectNodes('/Classes/Class')){
            if(!$class.Name){continue}
            $classes[$class.Name]=[ordered]@{
                skills=@($class.SelectNodes('ClassSkill')|ForEach-Object InnerText)
                slots=@($class.SelectNodes('./*[Level and FeatType]')|ForEach-Object { "$($_.Level)|$($_.FeatType)" })
            }
        }
        foreach($race in $doc.SelectNodes('/Races/Race')){ $races+=$race.Name }
        foreach($feat in $doc.SelectNodes('//*[Acquire="HeroicPastLife" or Acquire="RacialPastLife" or Acquire="IconicPastLife"]')){
            if($feat.Name -like 'Past Life: *'){
                $key=($feat.Name.Substring(11) -replace '[^a-zA-Z]','').ToLowerInvariant()
                $past[$key]="$($feat.Acquire)|$($feat.Name)"
            }
        }
    }
}
[xml]$feats=Get-Content (Join-Path $data 'Feats.xml') -Raw -Encoding utf8
$epic=@($feats.SelectNodes('//*[Acquire="EpicPastLife"]')|ForEach-Object Name)
$costs=[ordered]@{}
foreach($tree in 'Fighter_Ravager','Fighter_DragonLord','Duergar','Druid_SeasonsHerald','Druid_NaturesProtector','FeydarkIllusionist','Shifter','HorizonWalker','MagusOfTheEclipse','Shadowdancer','Reaper_GrimBarricade','Falconry','Reaper_DireThaumaturge','Reaper_DreadAdversary','PrimalAvatar','DraconicIncarnation','Fatesinger','ShiradiChampion'){
    [xml]$doc=Get-Content (Join-Path $data "EnhancementTrees/$tree.tree.xml") -Raw -Encoding utf8
    foreach($node in $doc.SelectNodes('//EnhancementTreeItem[InternalName and CostPerRank]')){
        foreach($choice in $node.SelectNodes('.//EnhancementSelection[Name and CostPerRank]')){
            $costs[$node.InternalName+'|'+$choice.Name]=[int[]]($choice.CostPerRank.InnerText.Trim() -split '[, ]+')
        }
        $costs[$node.InternalName]=[int[]]($node.CostPerRank.InnerText.Trim() -split '[, ]+')
    }
}
$selections=Get-Content (Join-Path $PSScriptRoot 'EnhancementIds.json') -Raw | ConvertFrom-Json
foreach($selection in $selections){
    if(!$costs.Contains($selection.id)){throw "Unknown enhancement $($selection.id)"}
}
[ordered]@{ selections=$selections; classes=$classes; races=$races; past=$past; epic=$epic; costs=$costs }|ConvertTo-Json -Depth 6 |Set-Content (Join-Path $PSScriptRoot 'BuildCatalog.json') -Encoding utf8
