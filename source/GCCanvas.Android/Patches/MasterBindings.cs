using System;
using System.Text.RegularExpressions;
using Il2CppGc;
using Il2CppGc.Battle.Object;
using Il2CppGc.Battle.UI.Detail;
using Il2CppGc.Database;
using Il2CppGc.Gacha;
using Il2CppGc.Quest;
using Il2CppGc.Shop;
using Il2CppGc.Museum;
using Il2CppGc.Atelier;
using Il2CppGc.SubUnit;
using Il2CppGc.UnitDetailPopup;
using Il2CppGc.UnitGetEffect;
using Il2CppGc.UnitScene;
using GCCanvas.Services;
using Il2CppTMPro;

namespace GCCanvas.Patches;

// Schema for fields which lose their origin during native view-model creation.
// Each role owns its own exact TMP slot. Labels are never identified by their
// hierarchy path, position, translated text or the last value in a recycled row.
internal static class MasterBindings
{
    private delegate bool Owns(TMP_Text label, string source);
    private sealed record Binding(string Table, string Field, Owns Matches, bool Reflow = false);

    private static Owns Slot<T>(Func<T, TMP_Text> select) where T : UnityEngine.Component =>
        (label, _) =>
        {
            var owner = label.GetComponentInParent<T>(true);
            return owner != null && select(owner) == label;
        };

    private static Owns Any(params Owns[] slots) => (label, source) =>
    {
        foreach (var owns in slots)
            if (owns(label, source)) return true;
        return false;
    };

    private static readonly Binding[] Roles =
    {
        new("slim_mShopProducts", "ml_name", Any(
            Slot<ShopProductInfoView>(v => v._productNameText),
            Slot<ShopTimeSalePopup>(v => v._productNameText))),
        new("slim_mShopProducts", "ml_description", Slot<ShopProductInfoView>(v => v._productDescriptionText)),
        new("slim_mLoadingTips", "ml_title", Slot<LoadingTipsPageParts>(v => v.title)),
        new("slim_mLoadingTips", "ml_desc", Slot<LoadingTipsPageParts>(v => v.desc)),
        new("mLayers", "ml_get_message", Slot<GetUnitAppearanceMessage>(v => v.unitAppearanceMessage)),
        new("mSubunits", "ml_get_message", Slot<GetUnitAppearanceMessage>(v => v.unitAppearanceMessage)),
        new("mLayers", "ml_name", Slot<GetUnitInformation>(v => v._cardData?.IsLayer == true ? v._mainNameText : null)),
        new("mUnits", "ml_name", Slot<GetUnitInformation>(v => v._cardData?.IsLayer == true ? v._subNameText : null)),
        new("mSubunits", "ml_name", Slot<GetUnitInformation>(v => v._cardData?.IsLayer == false ? v._mainNameText : null)),
        // Compact cards have room for three visual lines. Let TMP wrap the
        // prose continuously here. Popups and tips keep their authored breaks.
        new("mLayers", "ml_flavor_text", Slot<UnitProfileLayerScrollCell>(v => v._flavorText), Reflow: true),
        new("mLayers", "ml_flavor_text", Slot<LayerDetailPopupTabContentDescription>(v => v._description)),
        new("mUnits", "ml_flavor_text", Slot<UnitProfileInfoView>(v => v._flavor), Reflow: true),
        new("mUnits", "ml_cv_name", Any(
            Slot<UnitProfileInfoView>(v => v._cv),
            NaviVoice)),
        new("mSubunits", "ml_cv_name", Slot<SubUnitDetailVoiceProfileView>(v => v._cvNameText)),
        new("mSubunits", "ml_flavor_text", Slot<SubUnitDetailBasicProfileView>(v => v._flavorText), Reflow: true),
        new("mSubunits", "ml_roots", Any(
            Slot<SubUnitDetailBasicProfileView>(v => v._rootsText),
            Slot<SubUnitChangeButtonView>(v => v._subNameText),
            FavoriteSubUnitRoots)),
        new("mFactors", "ml_name", AnimatedShopSubUnitFactor),
        new("mTextConfig", "ml_value", FilterOption),
        new("mShopCategories", "ml_name", Slot<ShopCategoryFrame>(v => v._cellText)),
        new("mQuestAreas", "ml_name", Slot<QuestSymbol>(v => v.symbolNameText)),
        new("mNovelKeyWords", "ml_keyword", Any(
            Slot<NovelKeyWordDetailParts>(v => v.titleText),
            Slot<NovelKeyWordCell>(v => v.keywordText))),
        new("mNovelKeyWords", "ml_description", Slot<NovelKeyWordDetailParts>(v => v.detailText)),
        new("slim_mGachaGroups", "ml_name", Any(
            Slot<GachaTopController>(v => v._currentGachaTitle),
            Slot<GachaHistoryScrollCellPartGachaSection>(v => v._gachaName))),
        new("mNovels", "ml_title", Any(
            Slot<Il2CppGc.Novel.ContentScrollCell>(v => v._title),
            Slot<NovelContentView>(v => v._title),
            Slot<Il2CppGc.Profile.NaviCharaNovelScrollCell>(v => v._title),
            Slot<NovelOpenConfirmPopup>(v => v._novelTitle),
            Slot<GachaSlidePartsSkillOrAdultDetail>(v => v._storyName),
            EpisodeTitle)),
        new("mQuestStages", "ml_name", Any(
            StageNovelTitle,
            Slot<StageSelectBattleView>(v => v._title),
            Slot<QuestTitleView>(v => v._title),
            Slot<DayOfWeekQuestSkipStageScrollCell>(v => v._title),
            Slot<ChallengeQuestScrollCell>(v => v._title),
            Slot<Il2CppGc.Battle.UI.BattleMenuInfoView>(v => v._questName))),
        new("mSubunits", "ml_name", Any(
            Slot<SubUnitDetailStatusView>(v => v._nameText),
            Slot<SubUnitEnhanceInheritanceScrollCell>(v => v._nameText),
            Slot<SubUnitInfoFrame>(v => v._nameText),
            Slot<EnhanceCheckSubUnitFrame>(v => v._nameText),
            Slot<SelectedSubUnitParameterView>(v => v._name),
            Slot<SubUnitPaletteView>(v => v._name),
            Slot<UnitUltimateSubUnitConfigurationView>(v => v._subUnitName),
            Slot<GachaFactorScrollCell>(v => v._top?._subunitName),
            Slot<ShopTimeSaleChoiceProductView>(v => v._subUnitNameText),
            Slot<SubUnitChangeButtonView>(v => v._nameText),
            Slot<MuseumCuratorScrollCell>(v => v._curatorNameText),
            FavoriteSubUnitName,
            GachaSlideSubUnitName,
            AnimatedSubUnitName)),
        // Only a complete partner name. Joined ultimate titles use MasterJoin.
        new("mActiveSkills", "ml_name2", Slot<UnitUltimatePerformanceView>(v => v._name)),
        // Only dedicated art titles. A generic item/reward label can denote a
        // quest, a product or an art piece and must not be treated as art.
        new("mArtPieces", "ml_name", Any(
            Slot<MuseumCatalogPageRow>(v => v._artPieceName),
            Slot<MuseumCatalogIndexScrollCell>(v => v._nameText),
            Slot<MuseumArtPieceDetailPopup>(v => v._artPieceName),
            Slot<MuseumArtLevelUpArtPieceScrollCell>(v => v._artPieceNameText),
            Slot<MuseumOpenConditionPopup>(v => v._itemNameText),
            Slot<AtelierCraftResultArtPiecePopup>(v => v.rewardItemName))),
        new("mEnemies", "name", Slot<SharedEnemyInfoView>(v => v._name)),
        new("mTribes", "ml_name", Slot<RaceTypeView>(v => v._type)),
        new("mPassiveSkills", "ml_name", Any(
            Slot<LayerPassiveSkillCellView>(v => v._skillNameText),
            Slot<PassiveScrollCell>(v => v._nameText),
            Slot<EquipmentPassiveView>(v => v._skillNameText),
            Slot<LayerEnhanceLayerPassiveSkillContentView>(v => v._skillNameText),
            Slot<RewardPassiveSkillView>(v => v._name),
            Slot<MemorySkillDetailFrame>(v => v._nameText),
            Slot<SelectedEquipmentView>(v => v._passiveSkillName),
            Slot<CustomPassiveIconView>(v => v._skillNameText),
            Slot<CustomPassiveEffectListCell>(v => v._effectName),
            Slot<ItemDetailFactorGemView>(v => v._factorNameText),
            Slot<AthenesRecordEffectsScrollCell>(v => v._nameText),
            Slot<AthenesRecordSkillNodeReleaseView>(v => v._skillName),
            Slot<UnitPresentReleaseSkillView>(v => v._skillNameText),
            RankPassive))
    };

    private static bool EpisodeTitle(TMP_Text label, string source)
    {
        var cell = label.GetComponentInParent<EpisodeContentCellView>(true);
        return cell != null && (cell._normalObject?._titleText == label ||
            cell._r18Object?._titleText == label || cell._lockCloseObject?._titleText == label ||
            cell._lockObject?._titleText == label);
    }

    private static bool StageNovelTitle(TMP_Text label, string source)
    {
        var titles = label.GetComponentInParent<StageSelectNovelView>(true)?._titles;
        if (titles == null) return false;
        foreach (var title in titles)
            if (title == label) return true;
        return false;
    }

    // Filter names are collected before their controls are created, so they
    // cannot depend on TextConfig's immediately preceding lookup. Match a
    // current option, not a group title or a previously recycled label.
    private static bool FilterOption(TMP_Text label, string source)
    {
        if (source.Length > 96 || source.Contains('{')) return false;
        var toggle = label.GetComponentInParent<UnityEngine.UI.InertToggle>(true);
        if (toggle == null) return false;
        var single = toggle.GetComponentInParent<ToggleFilterGroup>(true)?._setting?.NameAndValues;
        if (single != null)
            foreach (var option in single)
                if (option?.Name == source) return true;
        var multi = toggle.GetComponentInParent<CheckBoxFilterGroup>(true)?._setting?.NameAndValues;
        if (multi != null)
            foreach (var option in multi)
                if (option?.Name == source) return true;
        return false;
    }

    // NaviCharaInfoView.Initialize assigns a literal. Reuse only its exact mUnits entry.
    private static bool NaviVoice(TMP_Text label, string source) =>
        source == "佐倉江美" && label.GetComponentInParent<Il2CppGc.Profile.NaviCharaInfoView>(true)?._cv == label;

    // During PopulateTextProcessingArray only read existing metrics. Asking TMP
    // for preferred sizes here would re-enter the parser.
    private static string Flow(TMP_Text text, string value)
    {
        try
        {
            var transform = text != null ? text.rectTransform : null;
            if (transform != null)
            {
                var rect = transform.rect;
                return BioFlow.Fit(value, rect.width, rect.height, text.fontSize, text.lineSpacing, text.characterSpacing);
            }
        }
        catch (Exception) { /* A recycled IL2CPP component can lose its transform. */ }
        return BioFlow.Fit(value, 0, 0, 0, 0, 0);
    }

    private static bool FavoriteSubUnitName(TMP_Text label, string source)
    {
        var view = label.GetComponentInParent<FavoriteCharacterContentView>(true);
        return view != null && view._firstName == label && view.Data?.UserSubUnit != null;
    }

    private static bool FavoriteSubUnitRoots(TMP_Text label, string source)
    {
        var view = label.GetComponentInParent<FavoriteCharacterContentView>(true);
        return view != null && view._secondName == label && view.Data?.UserSubUnit != null;
    }

    private static bool GachaSlideSubUnitName(TMP_Text label, string source)
    {
        var parts = label.GetComponentInParent<GachaSlidePartsUnitName>(true);
        if (parts == null || parts._subUnitId <= 0 || parts._layerId > 0 || parts._mainNameTexts == null) return false;
        foreach (var text in parts._mainNameTexts)
            if (text == label) return true;
        return false;
    }

    private static bool MatchesAnimatedText(string expected, string source) =>
        !string.IsNullOrEmpty(expected) &&
        (expected == source || expected.Replace("\n", "", StringComparison.Ordinal) == source.Replace("\n", "", StringComparison.Ordinal));

    private static bool AnimatedSubUnitName(TMP_Text label, string source)
    {
        var anim = label.GetComponentInParent<ExchangeCharacterNameAnimation>(true);
        if (anim == null || anim._text != label) return false;
        var shopCell = anim.GetComponentInParent<ShopExchangeCharacterScrollCell>(true);
        if (shopCell != null && shopCell._nameAnimation == anim && shopCell._data?.ProductData?.ItemType == 301)
            return MatchesAnimatedText(shopCell._data.FirstProductName, source);
        var selectCell = anim.GetComponentInParent<SelectUnitScrollCell>(true);
        if (selectCell != null && selectCell._nameAnimation == anim && selectCell._data?.UnitData?.ItemType == 301)
            return MatchesAnimatedText(selectCell._data.FirstUnitName, source);
        return false;
    }

    // Native ShopExchangeCharacterScrollCellData resolves SecondProductName for SubUnits (301)
    // via FactorMaster.get_Name, not SubUnitMaster.get_Roots.
    private static bool AnimatedShopSubUnitFactor(TMP_Text label, string source)
    {
        var anim = label.GetComponentInParent<ExchangeCharacterNameAnimation>(true);
        if (anim == null || anim._text != label) return false;
        var shopCell = anim.GetComponentInParent<ShopExchangeCharacterScrollCell>(true);
        return shopCell != null && shopCell._nameAnimation == anim &&
            shopCell._data?.ProductData?.ItemType == 301 &&
            MatchesAnimatedText(shopCell._data.SecondProductName, source);
    }

    private static bool RankPassive(TMP_Text label, string source)
    {
        // The rank stores a passive ID. The actual name comes from the passive.
        var row = label.GetComponentInParent<DungeonBattleRankConditionScrollCell>(true);
        return row != null && row._data?.EffectName == source &&
            (row._normalList?._effectNameText == label || row._grayOutList?._effectNameText == label);
    }

    private static bool TryFirstGetRareMessage(TMP_Text label, string source, TranslationManager master, out string target)
    {
        target = null;
        var effect = label.GetComponentInParent<FirstGetUnitEffect>(true);
        if (effect == null) return false;
        var slots = effect.messageTexts;
        if (slots == null) return false;
        for (int index = 0; index < slots.Length; index++)
        {
            if (slots[index] != label) continue;
            var allLines = new string[slots.Length];
            for (int i = 0; i < slots.Length; i++)
                allLines[i] = i == index ? source : slots[i]?.text;
            return master.TryRareGetLine(index, source, allLines, out target);
        }
        return false;
    }

    internal static bool TryTranslate(TMP_Text text, string source, out string target)
    {
        target = null;
        var master = Plugin.Trans;
        if (master == null || string.IsNullOrEmpty(source)) return false;
        if (TryFirstGetRareMessage(text, source, master, out target)) return true;
        // Resolve in managed memory before crossing the IL2CPP boundary.
        foreach (var role in Roles)
            if (master.TryField(role.Table, role.Field, source, out var value) && role.Matches(text, source))
            {
                target = role.Reflow ? Flow(text, value) : value;
                return true;
            }

        // Setup can inline SetMainText. Both bind the same name/value pair
        // to _mainText or _fullText. The separate duration label is excluded.
        int start = 0, length = source.Length;
        if (!master.TryField("mSkillEffectVisualConfigs", "ml_name", source, out var effect))
        {
            if (source.Length > 512 || source.AsSpan().IndexOfAny("<+-− 　\t".AsSpan()) < 0) return false;
            var match = EffectRow.Match(source);
            if (!match.Success) return false;
            var name = match.Groups["name"];
            if (name.Length == source.Length ||
                !master.TryField("mSkillEffectVisualConfigs", "ml_name", name.Value, out effect)) return false;
            start = name.Index;
            length = name.Length;
        }
        var cell = text.GetComponentInParent<TemporaryScrollCell>(true);
        if (cell != null ? cell._mainText != text && cell._fullText != text
                         : text.GetComponentInParent<BattleSkillEffectText>(true) == null) return false;
        target = length == source.Length ? effect : source[..start] + effect + source[(start + length)..];
        return true;
    }

    // The game supplies the value (including signs, rounding and markup).
    // Keep its exact bytes. A partial name or a free-form sentence cannot
    // satisfy this whole-row layout. The bare name still requires a field hit.
    private const string Color = @"<(?:color=)?#[0-9A-Fa-f]{3,8}>";
    private const string Gap = @"[ \t　]*";
    private static readonly Regex EffectRow = new(
        @"\A(?:<sprite[= ][^<>\r\n]{1,120}>)?" + Gap +
        "(?<labelColor>" + Color + @")?(?<name>[^<>\s+\-]{1,96})(?(labelColor)</color>)" +
        "(?:" + Gap + "(?<valueColor>" + Color + @")?[+\-−]?[0-9][0-9,]*(?:\.[0-9]+)?[%％]?(?(valueColor)</color>))?" +
        Gap + @"\z", RegexOptions.CultureInvariant);
}

