using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DdoMeter;

internal static class BuildExport
{
    record Profession(string[] skills,string[] slots);
    record Selection(string source,string tree,string id,string? choice,uint[] ids);
    record Catalog(Selection[] selections,Dictionary<string,Profession> classes,string[] races,Dictionary<string,string> past,string[] epic,Dictionary<string,int[]> costs);
    static Catalog Load()
    {
        using var data=typeof(BuildExport).Assembly.GetManifestResourceStream("BuildCatalog.json")!;
        return JsonSerializer.Deserialize<Catalog>(data)!;
    }
    static readonly Catalog catalog=Load();
    static readonly string[] Stats=["Strength","Dexterity","Constitution","Intelligence","Wisdom","Charisma"];
    static readonly string[] Skills=["Balance","Bluff","Concentration","Diplomacy","DisableDevice","Haggle","Heal","Hide","Intimidate","Jump","Listen","MoveSilently","OpenLock","Perform","Repair","Search","SpellCraft","Spot","Swim","Tumble","UMD"];
    static string Normalize(string text)=>Regex.Replace(text.ToLowerInvariant(),"[^a-z]","");
    static XElement Feat(string name,string type,int level=0)=>new("TrainedFeat",
        new XElement("FeatName",name),new XElement("Type",type),new XElement("LevelTrainedAt",level));

    static XElement Lives(CharacterSnapshot s,List<string> notes)
    {
        var result=new XElement("SpecialFeats");
        var ranks=new Dictionary<string,int>();
        foreach(var (field,value) in s.Values)
        {
            if(value is <1 or >3)continue;
            string key=field.ToLowerInvariant();
            string kind;
            int count=(int)value;
            if(key.StartsWith("feat_pastlife_") && key.EndsWith("_visible"))
            {
                key=key[14..^8];
                kind="IconicPastLife";
            }
            else if(key.StartsWith("feat_reinc") && key.Contains("_pastlife_"))
            {
                key=key.Split("_pastlife_")[1].Replace("_passive","");
                kind="HeroicPastLife";
                if(Regex.IsMatch(key,"_[123]$"))
                {
                    kind="RacialPastLife";
                    count=key[^1]-'0';
                    key=key[..^2];
                }
            }
            else continue;
            key=Normalize(key) switch {
                "drowelf"=>"drow","arcanetrickster"=>"roguearcanetrickster","shiftericonic"=>"razorclawshifter",
                "tabaxiiconic"=>"tabaxitrailblazer","eladriniconic"=>"eladrinchaosmancer","dhampiriconic"=>"darkbargainer",
                var k=>k };
            if(catalog.past.TryGetValue(key,out var entry) && entry.StartsWith(kind+"|"))
                ranks[entry]=Math.Max(ranks.GetValueOrDefault(entry),count);
        }
        // Game action toggle definitions identify the suffix. Only the visible
        // property counts ranks, irrespective of which stance is switched on.
        void Epic(string sphere,string suffix,string label)
        {
            int count=s.Get($"feat_epicpastlife_{sphere}_{suffix}_visible");
            string name=$"Past Life: {sphere} Sphere: {label}";
            if(count is >=1 and <=3 && catalog.epic.Contains(name))ranks["EpicPastLife|"+name]=count;
        }
        Epic("Arcane","alpha","Energy Criticals");
        Epic("Arcane","bravo","Enchant Weapon");
        Epic("Arcane","charlie","Arcane Alacrity");
        Epic("Arcane","echo","Ancient Knowledge");
        Epic("Arcane","magus","Eclipse Power");
        Epic("Divine","alpha","Power Over Life and Death");
        Epic("Divine","bravo","Brace");
        Epic("Divine","delta","Block Energy");
        Epic("Divine","echo","Ancient Blessings");
        Epic("Martial","alpha","Doublestrike");
        Epic("Martial","bravo","Skill Mastery");
        Epic("Martial","charlie","Fortification");
        Epic("Martial","delta","Trap Damage Absorption");
        Epic("Martial","echo","Ancient Tactics");
        Epic("Primal","alpha","Doubleshot");
        Epic("Primal","bravo","Fast Healing");
        Epic("Primal","charlie","Colors of the Queen");
        Epic("Primal","echo","Ancient Power");
        // Only infer a complete sphere
        // when every visible entry is capped and the sphere total agrees.
        foreach(var sphere in new[]{"Arcane","Divine","Martial","Primal"})
        {
            var entries=catalog.epic.Where(x=>x.StartsWith($"Past Life: {sphere} Sphere:")).ToArray();
            var visible=s.Values.Where(x=>x.Key.StartsWith($"feat_epicpastlife_{sphere}_",StringComparison.OrdinalIgnoreCase)
                && x.Key.EndsWith("_visible",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(entries.Length>0 && visible.Length==entries.Length && visible.All(x=>x.Value==3)
                && s.Get("Feat_Epic_PastLife_FeatCount_"+sphere)==entries.Length*3)
            {
                foreach(var name in entries)ranks["EpicPastLife|"+name]=3;
                notes.Add($"Inferred all {sphere} past lives from the capped sphere.");
            }
        }
        foreach(var (entry,count) in ranks.OrderBy(p=>p.Key))
        {
            var parts=entry.Split('|');
            for(int i=0;i<count;i++)result.Add(Feat(parts[1],parts[0]));
        }
        foreach(var kind in new[]{"Heroic","Racial","Iconic","Epic"})
        {
            int recorded=s.Get($"Feat_{kind}_PastLife_FeatCount");
            int mapped=ranks.Where(x=>x.Key.StartsWith(kind+"PastLife|")).Sum(x=>x.Value);
            if(recorded!=mapped)notes.Add($"{kind} past lives mapped {mapped} of {recorded} reported ranks.");
        }
        int total=s.Get("Feat_Total_PastLife_FeatCount");
        if(total>0 && total!=ranks.Values.Sum())notes.Add($"The game reports {total} total past lives. Individual ranks mapped to {ranks.Values.Sum()}.");
        return result;
    }

    static void Scores(CharacterSnapshot s,XElement build,int level,List<string> notes)
    {
        int[] cost=[0,1,2,3,4,5,6,8,10,13,16];
        int points=s.Get("Advancement_BuildPoints_Used");
        int[] advancement=Stats.Select(n=>s.Get(n+"_Advancement")).ToArray();
        int[] spend=new int[6];
        var possible=new List<int[]>();
        void Search(int i,int boosts,int remaining)
        {
            if(i==6)
            {
                if(boosts==0 && remaining==0)possible.Add((int[])spend.Clone());
                return;
            }
            for(int up=0;up<=boosts;up++)
            {
                int n=advancement[i]-up;
                if(n<0 || n>10 || remaining<cost[n])continue;
                spend[i]=n;
                Search(i+1,boosts-up,remaining-cost[n]);
            }
        }
        if(points is >=28 and <=36)Search(0,level/4,points);
        if(possible.Count==1)
        {
            spend=possible[0];
            var raised=Enumerable.Range(0,6).Where(i=>spend[i]!=advancement[i]).ToArray();
            if(raised.Length==1)for(int i=4;i<=level;i+=4) build.Add(new XElement("Level"+i,Stats[raised[0]]));
            notes.Add("Starting scores inferred from the point budget and advancement fields. Check level increases.");
        }
        else
        {
            spend=new int[6];
            notes.Add("Starting scores were ambiguous. Allocate ability points and level increases manually.");
        }
        build.Add(new XElement("AbilitySpend",new XElement("AvailableSpend",points>0?points:28),
            Stats.Select((name,i)=>new XElement(name[..3]+"Spend",spend[i]))));
    }

    public static XDocument Create(CharacterSnapshot s)
    {
        List<string> notes=["Unbalanced character snapshot.",..s.Notes];
        var classes=catalog.classes.Keys.Select(c=>(name:c,levels:s.Get("Character_"+c.Replace(" ","")+"Level")))
            .Where(c=>c.levels is >0 and <=20 && c.name is not ("Epic" or "Legendary")).ToArray();
        if(classes.Length is 0 or >3 || classes.Sum(c=>c.levels)>20)
            throw new InvalidOperationException("No reliable class levels found. Wait for character data and retry.");
        var order=new List<string>();
        foreach(var c in classes)
        {
            var name=c.name;
            if(name=="Fighter" && (s.Get("Character_Fighter_Subclass")==1879289395 || s.Has("enh_ftr_dragonlord_core_red_1")))
                name="Dragon Lord";
            else if(classes.Length==1 && s.Subclass!=null && catalog.classes.ContainsKey(s.Subclass))name=s.Subclass;
            order.AddRange(Enumerable.Repeat(name,c.levels));
        }
        if(classes.Length>1)notes.Add("Class totals are known. Level order is grouped by class.");
        int heroic=order.Count;
        int level=Math.Clamp(s.Get("Character_TotalLevel"),heroic,40);
        for(int i=heroic+1;i<=level;i++)order.Add(i<=30?"Epic":"Legendary");
        string? race=catalog.races.FirstOrDefault(r=>Normalize(r)==Normalize(s.Race??""));
        var racialTrees=catalog.races.Where(s.SpentTrees.Contains).ToArray();
        if(race==null && racialTrees.Length==1){
            race=racialTrees[0];
            notes.Add($"{race} inferred from racial tree. Check iconic variant.");
        }
        if(race==null && s.Has("feat_race_duergar_enlarge")) { race="Duergar"; notes.Add("Duergar inferred from racial abilities. Check iconic variant."); }
        if(race==null && s.Has("Feat_Race_Shifter_Traits")) { race="Shifter"; notes.Add("Shifter inferred from racial traits. Check iconic variant."); }
        if(race==null)notes.Add("Race unavailable. Human is a placeholder.");
        var alignment=(from a in new[]{"Lawful","True","Neutral","Chaotic"} from b in new[]{"Good","Neutral","Evil"}
            where (a!="True" || b=="Neutral") && !(a=="Neutral" && b=="Neutral") select a+" "+b)
            .FirstOrDefault(a=>Normalize(a)==Normalize(s.Alignment??""));
        if(alignment==null)notes.Add("Alignment unavailable. True Neutral is a placeholder.");
        var character=new XElement("Character",new XAttribute("version",1));
        foreach(var stat in Stats)character.Add(new XElement(stat[..3]+"Tome",Math.Clamp(s.Get(stat+"_Inherent"),0,8)));
        character.Add(Lives(s,notes));
        var tomes=new XElement("SkillTomes"); character.Add(tomes);
        var life=new XElement("Life",new XAttribute("version",1),new XElement("Name",$"Unbalanced - {order[0]} {level}"),
            new XElement("Race",race??"Human"),new XElement("Alignment",alignment??"True Neutral"),new XElement("SpecialFeats"));
        character.Add(life,new XElement("ActiveLifeIndex",0),new XElement("ActiveBuildIndex",0));
        var build=new XElement("Build",new XAttribute("version",1),new XElement("Level",level));
        life.Add(build);
        var unique=order.Take(heroic).Distinct().ToArray();
        for(int i=0;i<3;i++)build.Add(new XElement("Class"+(i+1),unique.ElementAtOrDefault(i)??"Unknown"));
        Scores(s,build,level,notes);
        var trained=order.Select(c=>new XElement("LevelTraining",new XElement("Class",c))).ToArray();
        var spent=new int[level];
        var classSkills=unique.SelectMany(c=>catalog.classes[c].skills).Select(Normalize).ToHashSet();
        foreach(var skill in Skills)
        {
            string key=skill=="UMD"?"UseMagicDevice":skill;
            tomes.Add(new XElement(skill,Math.Clamp(s.Get("Skill_"+key+"_Inherent"),0,5)));
            var ranks=s.Values.GetValueOrDefault("Skill_"+key+"_Base");
            int n=(int)Math.Round(ranks*(classSkills.Contains(Normalize(key))?1:2));
            if(n<=0 || n>2*(level+3))continue;
            for(int j=0;j<n;j++)
            {
                int slot=Math.Clamp((int)((long)j*(heroic+3)/n)-3,0,heroic-1);
                trained[slot].Add(new XElement("TrainedSkill",new XElement("Skill",skill)));
                spent[slot]++;
            }
        }
        notes.Add("Skill ranks are totals. Per-level training is approximate.");
        for(int i=0;i<level;i++)
        {
            var choices=s.Choices.Where(x=>x.Level==i+1).ToArray();
            int classLevel=order.Take(i+1).Count(x=>x==order[i]);
            var types=new List<string>();
            if(i+1 is 1 or 3 or 6 or 9 or 12 or 15 or 18)types.Add("Standard");
            if(catalog.classes.TryGetValue(order[i],out var cls))
                types.AddRange(cls.slots.Where(x=>x.StartsWith(classLevel+"|")).Select(x=>x.Split('|')[1]));
            var entries=new List<XElement>();
            for(int j=0;j<choices.Length;j++)
            {
                var choice=choices[j];
                var name=choice.Name??SkillsById(choice.Did);
                if(name==null)notes.Add($"Level {i+1} unresolved feat ID {choice.Did}.");
                else entries.Add(Feat(name,types.ElementAtOrDefault(j)??"Standard",i));
            }
            trained[i].Element("Class")!.AddAfterSelf(new XElement("SkillPointsAvailable",spent[i]),new XElement("SkillPointsSpent",spent[i]),entries);
            build.Add(trained[i]);
        }
        if(s.Choices.Count==0)notes.Add("No level-by-level feat choices available.");
        AddEnhancements(s,build,notes);
        var gear=new XElement("EquippedGear",new XElement("Name","Standard"),
            s.Gear.Select(g=>Equipment.Export(g.Key,g.Value,notes)));
        AddInserts(s,gear,notes);
        build.Add(new XElement("ActiveGear","Standard"),gear);
        notes.Add(s.Gear.Count==0 ? "No equipped item names were available." :
            "Gear uses equipped names and catalog base stats. Check upgrades, augments and filigrees.");
        notes.Add("Check trained feats, gear effects, augments, spells, destinies and Reaper allocations.");
        build.Add(new XElement("Notes",string.Join("\n",notes)));
        return new XDocument(new XElement("DDOBuilderCharacterData",character));
    }
    // Offline serialization uses a read-only copy of the site's alias data.
    // Only upstream DDOBuilderV2 elements belong in the build XML.
    record Socket(string name,string[] types,string[] tiers);
    record SocketCatalog(string[] filigrees,Socket[] augments);
    record Boost(string name,int value);
    static class GearData
    {
        static T Read<T>(string file){
            using var stream=typeof(BuildExport).Assembly.GetManifestResourceStream(file)!;
            return JsonSerializer.Deserialize<T>(stream)!;
        }
        internal static readonly SocketCatalog Catalog=Read<SocketCatalog>("socketCatalog.json");
        internal static readonly Dictionary<uint,string[]> Aliases=Read<Dictionary<uint,string[]>>("gearAliases.json");
        internal static readonly Dictionary<uint,string> Reaper=Read<Dictionary<uint,string>>("reaperBonuses.json");
        internal static readonly Dictionary<uint,Boost> Mythic=Read<Dictionary<uint,Boost>>("mythicEffects.json");
    }
    static void AddInserts(CharacterSnapshot s,XElement gear,List<string> notes)
    {
        static string Key(string text)=>Regex.Replace(text.ToLowerInvariant()
            .Replace("physical resistance rating","prr").Replace("magical resistance rating","mrr"),
            @"[+-]\d+%?\s+|[^a-z0-9]","");
        var weapon=new SortedDictionary<int,XElement>();
        var artifact=new SortedDictionary<int,XElement>();
        foreach(var (slot,inserts) in s.Inserts){
            if(gear.Element(slot) is not {} item)continue;
            var choices=new List<(string Name,int Index, XElement[] Slots)>();
            foreach(var (pos,label,did,_) in inserts){
                var names=new[]{label}.Concat(GearData.Aliases.GetValueOrDefault(did)??[]);
                if(pos>0){
                    var group=slot=="MainHand"?weapon:artifact;
                    bool rare=label.EndsWith("(Rare)",StringComparison.OrdinalIgnoreCase);
                    var raw=rare?label[..^6].Trim():label;
                    var name=names.FirstOrDefault(n=>GearData.Catalog.filigrees.Contains(n));
                    if(name==null){
                        var matches=GearData.Catalog.filigrees.Where(n=>Key(n)==Key(raw)).ToArray();
                        if(matches.Length==1)name=matches[0];
                    }
                    group[pos]=new XElement(slot=="MainHand"?"Filigree":"ArtifactFiligree",
                        new XElement("Name",name??raw),rare?new XElement("Rare"):null);
                }else if(pos==-2){
                    gear.SetElementValue("Personality",label);
                }else if(pos==-1){
                    if(GearData.Mythic.TryGetValue(did,out var boost))
                        item.Add(new XElement("ItemAugment",new XElement("Type","Mythic"),
                            new XElement("SelectedAugment",boost.name),new XElement("Value",boost.value)));
                    else if(GearData.Reaper.TryGetValue(did,out var bonus)){
                        var type="Reaper "+(slot switch{"MainHand"=>"Weapon","OffHand"=>"Shield",
                            "Ring1" or "Ring2"=>"Ring","Boots"=>"Boot",_=>slot});
                        if(GearData.Catalog.augments.Any(a=>a.name==bonus && a.types.Contains(type)))
                            item.Add(new XElement("ItemAugment",new XElement("Type",type),new XElement("SelectedAugment",bonus)));
                        else notes.Add($"{slot}: {label}.");
                    }else notes.Add($"{slot}: {label}.");
                }else{
                    var before=choices.Count;
                    foreach(var name in names){
                        var suffix=Regex.Match(name,@"^(.+?)\s+\+(\d+)%?$");
                        foreach(var a in GearData.Catalog.augments){
                            int index=-1;
                            if(a.tiers.Length==0){
                                if(!a.name.Equals(name,StringComparison.OrdinalIgnoreCase))continue;
                            }else if(!suffix.Success || !a.name.Equals(suffix.Groups[1].Value,StringComparison.OrdinalIgnoreCase)
                                || (index=Array.IndexOf(a.tiers,suffix.Groups[2].Value))<0)continue;
                            var fits=item.Elements("ItemAugment").Where(x=>a.types.Contains((string?)x.Element("Type")))
                                .OrderBy(x=>Array.IndexOf(a.types,(string?)x.Element("Type"))).ToArray();
                            if(fits.Length>0){choices.Add((a.name,index,fits));break;}
                        }
                        if(choices.Count>before)break;
                    }
                    if(choices.Count==before)notes.Add($"{slot}: check {label}.");
                }
            }
            foreach(var choice in choices.OrderBy(c=>c.Slots.Length)){
                var socket=choice.Slots.FirstOrDefault(x=>x.Element("SelectedAugment")==null);
                if(socket==null){notes.Add($"{slot}: check {choice.Name}.");continue;}
                socket.Add(new XElement("SelectedAugment",choice.Name),new XElement("SelectedLevelIndex",Math.Max(0,choice.Index)));
            }
        }
        gear.Add(new XElement("NumFiligrees",weapon.Keys.LastOrDefault()));
        foreach(var group in new[]{weapon,artifact})
            for(int i=1;i<=group.Keys.LastOrDefault();i++)
                gear.Add(group.GetValueOrDefault(i)??new XElement(group==weapon?"Filigree":"ArtifactFiligree"));
    }
    static string? SkillsById(uint id)=>DdoMeter.Skills.Find(id,"")?.Name switch {
        "Whirlwind Attack"=>"Whirlwind Attack","Trip"=>"Trip","Sunder"=>"Sunder",_=>null };
    static void AddEnhancements(CharacterSnapshot s,XElement build,List<string> notes)
    {
        const string sh="Season's Herald", np="Nature's Protector", fey="Feydark Illusionist",
            mag="Magus of the Eclipse", shadow="Shadowdancer", grim="Grim Barricade";
        static string Category(string tree)=>tree switch {
            mag or shadow or "Primal Avatar" or "Draconic Incarnation" or "Fatesinger" or "Shiradi Champion"=>"Destiny",grim or "Dire Thaumaturge" or "Dread Adversary"=>"Reaper",_=>"Enhancement"};
        var trees=new Dictionary<string,XElement>();
        void Train(string tree,string id,int ranks,string? choice)
        {
            if(!trees.TryGetValue(tree,out var node))trees[tree]=node=new XElement(Category(tree)+"SpendInTree",
                new XElement("TreeName",tree),new XElement("TreeVersion",1));
            node.Add(new XElement("TrainedEnhancement",new XElement("EnhancementName",id),
                choice==null?null:new XElement("Selection",choice),new XElement("Ranks",ranks)));
        }
        var covered=new HashSet<string>();
        foreach(var (source,selected) in s.SelectedRanks){
            var options=catalog.selections.Where(row=>row.source.Equals(source,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(options.Length==0)continue;
            var purchased=selected.ToHashSet();
            foreach(var row in options){
                int count=row.ids.Count(purchased.Contains);
                if(count>0)Train(row.tree,row.id,count,row.choice);
            }
            if(purchased.IsSubsetOf(options.SelectMany(row=>row.ids)))covered.Add(options[0].tree);
        }
        void Add(string trigger,string tree,string id,int ranks=1,string? choice=null)
        {
            if(!s.Has(trigger) || covered.Contains(tree))return;
            if(trees.TryGetValue(tree,out var node) && node.Elements("TrainedEnhancement").Any(e=>e.Element("EnhancementName")?.Value==id))return;
            Train(tree,id,ranks,choice);
        }
        const string rav="Ravager (Fighter)", dl="Dragon Lord", du="Duergar";
        Add("Benefit_Fighter_IntimidatingRage_1",rav,"DLRavCore1");
        Add("Benefit_Fighter_PainTouch_1",rav,"DLRavCore2");
        Add("Benefit_Fighter_Demoralizing_1",rav,"DLRavCore3");
        Add("Benefit_Fighter_Hate_3",rav,"DLRavHate");
        Add("Benefit_Fighter_Doyoulikepain_3",rav,"DLRavDoYouLikePain",3);
        Add("Benefit_Fighter_IlikePain_3",rav,"DLRavILikePain",3);
        Add("Benefit_Fighter_FighterPowerAttack_3",rav,"DLRavDraconicPowerAttack");
        Add("enh_ftr_dragonlord_core_red_1",dl,"DragonLordCore1",1,"Soul of the Red Dragon");
        Add("enh_ftr_dragonlord_core_2",dl,"DragonLordCore2");
        Add("enh_ftr_dragonlord_core_3",dl,"DragonLordCore3");
        Add("enh_ftr_dragonlord_hasteboost_3",dl,"DragonLordActionBoost",1,"Action Boost: Haste");
        Add("enh_ftr_dragonlord_roar_1",dl,"DragonLordDragonsRoar");
        Add("enh_ftr_dragonlord_trance_str_3",dl,"DragonLordMightOrOutburst",1,"Might in Order");
        Add("enh_ftr_dragonlord_strikethrough_3",dl,"DragonLordMartialSuperioirity",3,"Dragon Lord: Martial Superiority: Improved Second Strikes");
        Add("enh_duergar_core_1",du,"DuergarCore1");
        Add("enh_duergar_forgemaster_1",du,"DuergarForgemaster");
        Add("enh_duergar_sizemastery_1",du,"DuergarSizeMastery");
        foreach(var (letter,roman) in new[]{("a","I"),("b","II"),("c","III"),("d","IV")})
        {
            Add($"enh_duergar_shape_{letter}_1",du,"DuergarShape"+roman);
            if(letter is "a" or "b"){
                Add($"enh_ftr_dragonlord_tactician_{letter}_1",dl,"DragonLordBattlefieldTactician"+roman);
                Add($"enh_ftr_dragonlord_protection_{letter}_1",dl,"DragonLordDragonsProtection"+roman);
            }
        }
        void Ranked(string prefix,string tree,string id,string? choice=null)
        {
            for(int n=3;n>=1;n--)
                if(s.Has(prefix+"_"+n)){Add(prefix+"_"+n,tree,id,n,choice);return;}
        }
        const string dr="Benefit_Druid_", fd="enh_feydark_", mo="enh_destiny2_magusoftheeclipse_",
            sd="enh_destiny2_shadowdancer_", gr="enh_reaper_";
        // Later Season's Herald cores require the earlier cores.
        string core=dr+(s.Has(dr+"Hierophant_1")?"Hierophant_1":s.Has(dr+"StormofVengeance_1")?"StormofVengeance_1":"Sunburst_1");
        for(int i=1;i<=(s.Has(dr+"Hierophant_1")?6:s.Has(dr+"StormofVengeance_1")?5:4);i++)
            Add(core,sh,"SHCore"+i);
        foreach(var (n,roman) in new[]{(1,"I"),(2,"II"),(3,"III"),(4,"IV")}){
            Add(dr+"WaxandWane_"+n,sh,"SHWaxAndWane"+roman);
            Add(mo+"core_"+n,mag,"U51MagusOfTheEclipseCore"+n);
            Add(sd+"core_"+n,shadow,"U51ShadowdancerCore"+n);
            Add(gr+"defensecore_"+n,grim,"GrimCore"+n);
            Ranked(gr+"prr_"+(char)('a'+n-1),grim,"GrimBulwarkShroud"+roman,"PRR");
            if(n<=3){
                Add(gr+"con_"+n,grim,"GrimAbility"+roman);
                Ranked(gr+"dodge_"+(char)('a'+n-1),grim,"GrimReapersEvasion"+roman);
                Add(fd+"spellcrit_"+n,fey,"FeydarkMagicalAttunement"+roman);
            }
            if(n<=2){
                Add(dr+"Wisdom_SeasonsHerald_"+n,sh,"SHAbility"+roman);
                Add(dr+"naturesprotector_core_"+n,np,"NPCore"+n);
                Add(fd+"wis_"+n,fey,"FeydarkAbility"+roman,1,"Wisdom");
            }
        }
        Ranked(dr+"Shared_Spirit",sh,"SHSharedSpirit");
        Ranked(dr+"SeasonsHeraldSkills",sh,"SHDruidicWisdom");
        Add(dr+"StrengthoftheSolstice_1",sh,"SHStrengthOfTheSolstice");
        Add(dr+"WintersHeart_1",sh,"SHWintersHeart");
        Add(dr+"AutumnalSusurrus_1",sh,"SHAutumnWinds");
        Ranked(dr+"EfficientMetamagic_Maximize",sh,"SHImprovedMetamagicsI","Efficient Maximize");
        if(s.Has(dr+"EfficientMetamagic_Maximize_1"))notes.Add("Check Efficient Maximize placement. Assumed first metamagic slot.");
        Ranked(dr+"naturesprotector_fey_beast",np,"NPFeysBlessing");
        Ranked(dr+"naturesprotector_improved_defense_resistance",np,"NPImprovedNaturesDefenseI","Enchanted Defense");
        Add("enh_horizonwalker_core_1","Horizon Walker","HWCore1");
        foreach(int n in new[]{1,3,5})Add("enh_shifter_core_"+n,"Shifter","ShifterCore"+n);
        Ranked("enh_shifter_conrage","Shifter","ShifterHardyShifting");
        Add(fd+"core_2_wis",fey,"FeydarkCore2",1,"Wisdom");
        Ranked(fd+"skills",fey,"FeydarkExplorer");
        Ranked(fd+"spellpoints",fey,"FeydarkStudyTheArcane");
        Add(fd+"invis_guard_1",fey,"FeydarkRefraction");
        if(s.Has(fd+"magearmor_1"))Add(fd+"shield_1",fey,"FeydarkYouveGotMyBack");
        Add(mo+"greaterbeams_1",mag,"U51MagusGreaterBeams");
        Ranked(mo+"spelldcs_evocation",mag,"U51MagusPartialEclipse","Evocation");
        Add(mo+"zerodegreecomet_1",mag,"U51MagusCosmos",1,"Zero Degree Comet");
        Add(mo+"lunarimbuement_1",mag,"U51MagusLunarImbuement");
        Add(mo+"moonlance_1",mag,"U51MagusMoonLance",1,"Moon Lance");
        Ranked(mo+"imperceptiblecasting",mag,"MoEImperceptableCasting");
        Add(mo+"epicmoment_1",mag,"U51MagusTimeStop");
        Ranked(mo+"piercingspellcraft",mag,"U51MagusPiercingSpellcraft");
        Add(mo+"moonlight_cold_1",mag,"U51MagusMoonlight",1,"Cold Light of the Moon");
        Add(mo+"enhancedmetamagics_intensify_1",mag,"U51MagusEpicMetamagicFeatsIntensify");
        Ranked(mo+"totaleclipse",mag,"U51MagusTotalEclipse");
        Ranked(mo+"enhancedmetamagics_maximize",mag,"U51MagusEnhancedMetamagics","Maximize");
        Add(mo+"lunarpower_1",mag,"U51MagusLunarPower");
        Ranked(mo+"starlight",mag,"U51MagusStarlight");
        Ranked(sd+"coverofdarkness",shadow,"U51ShadowdancerCoverOfDarkness");
        Ranked(sd+"lithe",shadow,"U51ShadowdancerLithe");
        Add(sd+"spellfocus_necro_1",shadow,"U51ShadowdancerSpellFocus",1,"Necromancy");
        Add(sd+"nightmarelance_1",shadow,"U51ShadowdancerEpicStrike",1,"Nightmare Lance");
        Ranked(gr+"will_a",grim,"GrimReapersSaveI","Will Save");
        foreach(var group in trees.Keys.GroupBy(Category))
            build.Add(new XElement(group.Key+"_SelectedTrees",group.Select(n=>new XElement("TreeName",n))));
        build.Add(trees.Values);
        var outstanding=new HashSet<string>(s.TreeSpend.Keys);
        foreach(var (name,tree) in trees)
        {
            int points=0,ranks=0;
            foreach(var entry in tree.Elements("TrainedEnhancement"))
            {
                int count=(int)entry.Element("Ranks")!;
                ranks+=count;
                string key=(string)entry.Element("EnhancementName")!;
                var prices=catalog.costs.GetValueOrDefault(key+"|"+(string?)entry.Element("Selection"))??catalog.costs[key];
                for(int i=0;i<count;i++)points+=prices[Math.Min(i,prices.Length-1)];
            }
            var source=catalog.selections.FirstOrDefault(x=>x.tree==name)?.source??name;
            if(s.TreeSpend.TryGetValue(source,out int spent) && points==spent)outstanding.Remove(source);
            notes.Add($"{name}: {points} AP mapped across {ranks} {(ranks==1?"rank":"ranks")}.");
        }
        if(outstanding.Count>0)notes.Add("Check AP totals for "+string.Join(", ",outstanding)+".");
    }
}
