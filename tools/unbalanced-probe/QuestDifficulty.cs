using DdoMeter;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

internal record QuestReport(string? Title,int? Mode,int? Level,int? Skulls,ExperienceType Xp)
{
    internal bool Matches(string? title)=>string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(title)
        || string.Equals(Title.Trim(),title.Trim(),StringComparison.OrdinalIgnoreCase);

    internal static string Label(QuestReport? report,int? mode,int cached,int epicBase,bool explorer=false,int heroicBase=0,int level=0,bool selectable=false)
    {
        var raw=report?.Mode??mode;
        if(explorer){
            if(selectable){
                var rank=report?.Skulls is >=1 and <=10?report.Skulls.Value:cached;
                var explicitLabel=Label(report,mode,cached,epicBase);
                if(raw!=null && explicitLabel!="Unknown" && !explicitLabel.Contains("tier unknown"))
                    return explicitLabel+" · Explorer";
                // A wilderness can lack an XP report. Reaper eligibility can rule out
                // one of two definitions, but a skull count alone cannot select a tier.
                if(rank is >=1 and <=10){
                    string high=epicBase>=30?"Legendary":"Epic";
                    string? tier=epicBase==0 && heroicBase>0?"Heroic":heroicBase==0 && epicBase>0?high:
                        level is >0 and <20 && heroicBase>0?"Heroic":
                        level>=20 && heroicBase>0 && level>heroicBase+4 && epicBase>0?high:null;
                    return tier==null?$"R{rank} · Explorer":$"{tier} R{rank} · Explorer (tier inferred)";
                }
            }
            if(selectable)return "Explorer · Difficulty unknown";
            // Cached skulls can still describe the previous dungeon in a wilderness.
            var branch=ZoneReader.Difficulty(raw,null);
            if(branch.StartsWith("Heroic ") || (heroicBase>0 && (epicBase==0 || level is >0 and <20)))return "Heroic Explorer";
            if(branch.StartsWith("Epic ") || (heroicBase==0 && epicBase>0))
                return epicBase>=30?"Legendary Explorer":"Epic Explorer";
            return "Explorer";
        }
        var skulls=report?.Skulls is >=1 and <=10 ? report.Skulls.Value : cached;
        var label=ZoneReader.Difficulty(raw,skulls);
        // Mode 11 also appeared on a level 39 report for a CR 11/37 quest.
        if(raw==11 && label.StartsWith("Heroic ") && epicBase>=20 && report?.Level is int cr &&
           cr>=epicBase && cr<=epicBase+2 && cr>heroicBase+2)label="Epic "+label[7..];
        // The SDK shares the Epic difficulty codes across Epic and Legendary.
        // Prefer the unadjusted CR over XP type or a difficulty-adjusted level.
        if(label.StartsWith("Epic ",StringComparison.Ordinal)){
            bool legendary=epicBase>0 ? epicBase>=30 :
                report?.Level>=32 || report?.Xp==ExperienceType.Legendary;
            if(legendary)return "Legendary "+label[5..];
            if(epicBase==0 && report?.Level is 30 or 31)
                return label[5..]+" (tier unknown)";
        }
        if(label=="Unknown" && skulls is >=1 and <=10)return $"R{skulls} (tier unknown)";
        return label;
    }
}

public sealed partial class Plugin
{
    QuestReport? activeReport,pendingReport;
    int epicBase,cachedSkulls,heroicBase;
    bool explorer,selectable;
    int? dungeonMode;

    internal static (int Epic,int Heroic,bool Explorer,bool Selectable) QuestInfo(IDdoGameDataProvider provider,uint quest)
    {
        if(quest==0)return default;
        try{
            var props=provider.PropertyMaster.GetPropertyCollection(quest);
            return ((int)Id(props,P.Quest_CR_Epic),(int)Id(props,P.Quest_CR_Normal),Id(props,P.Quest_IsAdventureArea)!=0,
                Id(props,P.Quest_AdventureAreaHasQuestDifficulties)!=0);
        }catch{return default;}
    }

    void ReceiveReport(IQuestExperienceReport e)
    {
        var report=new QuestReport(e.QuestName,e.Difficulty is <=int.MaxValue?(int?)e.Difficulty:null,
            e.QuestLevel,e.ReaperSkullLevel,e.ExperienceType);
        lock(gate){
            if(timer.Loading || timer.Waiting || zone.QuestId==0 || !report.Matches(zone.Quest)){
                pendingReport=report;
                return;
            }
            activeReport=report;
            pendingReport=null;
            zone=zone with {Difficulty=QuestReport.Label(report,dungeonMode,cachedSkulls,epicBase,explorer,heroicBase,zone.Level??0,selectable)};
        }
    }
}
