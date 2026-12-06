using Dalamud.Game;
using Dalamud.Plugin.Services;
using System.Globalization;

namespace MinionMirage.Localization;

public sealed class Localizer(Configuration configuration, IClientState clientState)
{
    public UiLanguage EffectiveLanguage => configuration.UiLanguage == UiLanguage.Automatic
        ? FromClientLanguage(clientState.ClientLanguage)
        : configuration.UiLanguage;

    public string Get(UiTextKey key, params object[] arguments)
    {
        var value = Strings.TryGetValue(EffectiveLanguage, out var language)
            && language.TryGetValue(key, out var localized)
                ? localized
                : English[key];

        return arguments.Length == 0
            ? value
            : string.Format(CultureInfo.CurrentCulture, value, arguments);
    }

    public string GetLanguageName(UiLanguage language) => language switch
    {
        UiLanguage.Automatic => Get(UiTextKey.Automatic),
        UiLanguage.English => Get(UiTextKey.English),
        UiLanguage.Japanese => Get(UiTextKey.Japanese),
        UiLanguage.German => Get(UiTextKey.German),
        UiLanguage.French => Get(UiTextKey.French),
        _ => language.ToString(),
    };

    private static UiLanguage FromClientLanguage(ClientLanguage language) => language switch
    {
        ClientLanguage.Japanese => UiLanguage.Japanese,
        ClientLanguage.German => UiLanguage.German,
        ClientLanguage.French => UiLanguage.French,
        _ => UiLanguage.English,
    };

    private static readonly IReadOnlyDictionary<UiTextKey, string> English =
        new Dictionary<UiTextKey, string>
        {
            [UiTextKey.Automatic] = "Automatic",
            [UiTextKey.English] = "English",
            [UiTextKey.Japanese] = "Japanese",
            [UiTextKey.German] = "German",
            [UiTextKey.French] = "French",
            [UiTextKey.Settings] = "Settings",
            [UiTextKey.UiLanguage] = "UI language",
            [UiTextKey.FootstepSound] = "Footstep sound",
            [UiTextKey.MinionFootsteps] = "Minion",
            [UiTextKey.NpcFootsteps] = "NPC",
            [UiTextKey.HideMinionOwnerName] = "Hide the owner name on transformed minions",
            [UiTextKey.UseNpcNameOnMinionNameplate] = "Use the NPC's name on transformed minions",
            [UiTextKey.ReleaseNotes] = "Release notes",
            [UiTextKey.ReleaseNotesRestrictedAreaDisplay] = "The former experimental option is now Show minions in restricted areas under Settings. When enabled, your summoned minion reappears after you enter a restricted area. The game’s minion icons can summon or dismiss it there. Your saved preference carries over. This setting may crash the game.",
            [UiTextKey.ReleaseNotesContextVisibility] = "Set minion visibility separately for cutscenes and battle content. Turning either setting off hides your minion while keeping it summoned. Battle cutscenes require both settings to be on for the minion to appear.",
            [UiTextKey.ReleaseNotesNameplateSettings] = "You can hide the owner’s name and independently use the selected NPC’s name on transformed minions. Both settings apply to all three Wind-up Leader appearances.",
            [UiTextKey.ReleaseNotesGPoseGaze] = "With Face Camera enabled in Group Pose, supported transformed minions now aim their head and eyes toward the camera. Track Camera makes their eyes follow camera movement.",
            [UiTextKey.ReleaseNotesSummonFade] = "NPC appearances now follow the game’s fade during normal minion summons.",
            [UiTextKey.ReleaseNotesTravelRecovery] = "Minions that disappear during a teleport or area transition now reappear after arrival.",
            [UiTextKey.ReleaseNotesLeader] = "Wind-up Leader now offers a choice of Kan-E-Senna, Merlwyb, or Raubahn.",
            [UiTextKey.ReleaseNotesPrishe] = "Added Wind-up Prishe. When summoned, it takes on Prishe's appearance.",
            [UiTextKey.ReleaseNotesFootsteps] = "Choose Minion or NPC under Settings > Footstep sound. The choice is saved and takes effect on the next footstep, without resummoning. Both use the NPC animation's contact events; movement speed and model scale are unchanged.",
            [UiTextKey.ReleaseNotesMenu] = "Added Release notes to the menu bar.",
            [UiTextKey.ReleaseNotesBeta9] = "NPC conversion now updates the cached model type and character audio settings together with the appearance. The original values are retained for the existing restoration path.",
            [UiTextKey.ShowMinionsInRestrictedAreas] = "Show minions in restricted areas",
            [UiTextKey.ShowMinionsInRestrictedAreasHelp] = "Keeps your summoned minion when you enter a restricted area.\nUse the game's minion icons to summon or dismiss there.\nThis may crash the game.",
            [UiTextKey.ShowMinionsDuringCutscenes] = "Show minions during cutscenes",
            [UiTextKey.ShowMinionsDuringBattleContent] = "Show minions in battle content",
            [UiTextKey.MinionContextVisibilityHelp] = "Turning this off hides your minion while keeping it summoned.\nIn a battle cutscene, both settings must be on.\nRestricted areas also use the restricted-area setting.",
            [UiTextKey.MinionContextVisibilityUnavailable] = "Could not apply the cutscene and battle visibility settings.",
            [UiTextKey.Search] = "Search minions or NPCs",
            [UiTextKey.All] = "All",
            [UiTextKey.Human] = "Human",
            [UiTextKey.AdultHuman] = "Adult human",
            [UiTextKey.YoungHuman] = "Young human",
            [UiTextKey.DemiHuman] = "Demi-human",
            [UiTextKey.Monster] = "Monster",
            [UiTextKey.CardView] = "Cards",
            [UiTextKey.ListView] = "List",
            [UiTextKey.Target] = "Target",
            [UiTextKey.ActiveMappings] = "{0} / {1} active",
            [UiTextKey.VisibleMappings] = "{0} / {1} shown",
            [UiTextKey.NoResults] = "No mappings match the current search and filter.",
            [UiTextKey.EnableAll] = "Enable all",
            [UiTextKey.DisableAll] = "Disable all",
            [UiTextKey.Enabled] = "Enabled",
            [UiTextKey.Disabled] = "Disabled",
            [UiTextKey.NotOwned] = "Not owned",
        };

    private static readonly IReadOnlyDictionary<UiLanguage, IReadOnlyDictionary<UiTextKey, string>> Strings =
        new Dictionary<UiLanguage, IReadOnlyDictionary<UiTextKey, string>>
        {
            [UiLanguage.English] = English,
            [UiLanguage.Japanese] = Translate(new Dictionary<UiTextKey, string>
            {
                [UiTextKey.Automatic] = "自動",
                [UiTextKey.English] = "英語",
                [UiTextKey.Japanese] = "日本語",
                [UiTextKey.German] = "ドイツ語",
                [UiTextKey.French] = "フランス語",
                [UiTextKey.Settings] = "設定",
                [UiTextKey.UiLanguage] = "UI言語",
                [UiTextKey.FootstepSound] = "足音",
                [UiTextKey.MinionFootsteps] = "ミニオン",
                [UiTextKey.NpcFootsteps] = "NPC",
                [UiTextKey.HideMinionOwnerName] = "変換したミニオンの所有者名を非表示",
                [UiTextKey.UseNpcNameOnMinionNameplate] = "ミニオンの表示名を変換先NPC名にする",
                [UiTextKey.ReleaseNotes] = "リリースノート",
                [UiTextKey.ReleaseNotesRestrictedAreaDisplay] = "実験機能を「召喚禁止エリアでもミニオンを表示」として設定に移しました。ONにすると、召喚中のミニオンが禁止エリアに入ったあとに再表示され、そのエリア内でもゲームのアイコンで召喚・返還できます。既存の設定値は引き継がれます。この設定を使うと、ゲームがクラッシュする可能性があります。",
                [UiTextKey.ReleaseNotesContextVisibility] = "カットシーン中とバトルコンテンツ中のミニオン表示を個別に設定できます。OFFの場面では、召喚状態を保ったまま非表示にします。バトルコンテンツ中のカットシーンでは、両方がONのときに表示を許可します。",
                [UiTextKey.ReleaseNotesNameplateSettings] = "変換したミニオンの所有者名を非表示にする設定と、表示名を変換先NPC名にする設定を追加しました。マメット・リーダーの3種類にも適用されます。",
                [UiTextKey.ReleaseNotesGPoseGaze] = "グループポーズで、対応する変換済みミニオンもカメラに頭と目を向けられるようにしました。視線追従を有効にすると、目がカメラの動きに追従します。",
                [UiTextKey.ReleaseNotesSummonFade] = "通常のミニオン召喚では、ゲーム標準のフェードに合わせて変換先NPCの姿を表示するよう調整しました。",
                [UiTextKey.ReleaseNotesTravelRecovery] = "テレポやエリア移動で消えたミニオンを、到着後に再表示するようにしました。",
                [UiTextKey.ReleaseNotesLeader] = "マメット・リーダーで、カヌ・エ・センナ、メルウィブ、ラウバーンの姿を選べるようになりました。",
                [UiTextKey.ReleaseNotesPrishe] = "マメット・プリッシュに対応しました。召喚するとプリッシュの姿に変わります。",
                [UiTextKey.ReleaseNotesFootsteps] = "設定 → 足音 でミニオン／NPCの音を選べるようになりました。選択は保存され、再召喚せず次の足音から反映されます。どちらもNPCのモーションの接地イベントを使い、移動速度・倍率は変更しません。",
                [UiTextKey.ReleaseNotesMenu] = "メニューバーにリリースノートを追加しました。",
                [UiTextKey.ReleaseNotesBeta9] = "NPCへの変換時に、外見と一緒にモデル種別のキャッシュと音設定を更新するよう修正しました。元の値は既存の復元処理で戻すために保持します。",
                [UiTextKey.ShowMinionsInRestrictedAreas] = "召喚禁止エリアでもミニオンを表示",
                [UiTextKey.ShowMinionsInRestrictedAreasHelp] = "召喚したまま禁止エリアに入ると、同じミニオンを自動で再表示します。\nエリア内でもゲーム内のアイコンで召喚・返還できます。\nゲームがクラッシュする可能性があります。",
                [UiTextKey.ShowMinionsDuringCutscenes] = "カットシーン中にミニオンを表示",
                [UiTextKey.ShowMinionsDuringBattleContent] = "バトルコンテンツ中にミニオンを表示",
                [UiTextKey.MinionContextVisibilityHelp] = "OFFの間は、召喚状態を保ったままミニオンを非表示にします。\nバトルコンテンツ内のカットシーンでは両方がONのときに表示を許可します。\n召喚禁止エリアでは、召喚禁止エリア用の設定も適用されます。",
                [UiTextKey.MinionContextVisibilityUnavailable] = "カットシーンとバトルコンテンツの表示設定を適用できませんでした。",
                [UiTextKey.Search] = "ミニオン名・NPC名で検索",
                [UiTextKey.All] = "すべて",
                [UiTextKey.Human] = "ヒューマン",
                [UiTextKey.AdultHuman] = "Adultヒューマン",
                [UiTextKey.YoungHuman] = "Youngヒューマン",
                [UiTextKey.DemiHuman] = "デミヒューマン",
                [UiTextKey.Monster] = "モンスター",
                [UiTextKey.CardView] = "カード",
                [UiTextKey.ListView] = "リスト",
                [UiTextKey.Target] = "変換先",
                [UiTextKey.ActiveMappings] = "{0} / {1} 有効",
                [UiTextKey.VisibleMappings] = "{0} / {1} 件",
                [UiTextKey.NoResults] = "検索・フィルター条件に一致する項目はありません。",
                [UiTextKey.EnableAll] = "一括ON",
                [UiTextKey.DisableAll] = "一括OFF",
                [UiTextKey.Enabled] = "有効",
                [UiTextKey.Disabled] = "無効",
                [UiTextKey.NotOwned] = "未所持",
            }),
            [UiLanguage.German] = Translate(new Dictionary<UiTextKey, string>
            {
                [UiTextKey.Automatic] = "Automatisch",
                [UiTextKey.English] = "Englisch",
                [UiTextKey.Japanese] = "Japanisch",
                [UiTextKey.German] = "Deutsch",
                [UiTextKey.French] = "Französisch",
                [UiTextKey.Settings] = "Einstellungen",
                [UiTextKey.UiLanguage] = "UI-Sprache",
                [UiTextKey.FootstepSound] = "Schrittgeräusche",
                [UiTextKey.MinionFootsteps] = "Begleiter",
                [UiTextKey.NpcFootsteps] = "NPC",
                [UiTextKey.HideMinionOwnerName] = "Besitzernamen bei verwandelten Begleitern ausblenden",
                [UiTextKey.UseNpcNameOnMinionNameplate] = "NPC-Namen bei verwandelten Begleitern anzeigen",
                [UiTextKey.ReleaseNotes] = "Versionshinweise",
                [UiTextKey.ReleaseNotesRestrictedAreaDisplay] = "Die bisherige experimentelle Option findet sich jetzt unter Einstellungen als Begleiter auch in gesperrten Bereichen anzeigen. Ist sie aktiv, erscheint dein gerufener Begleiter beim Betreten eines gesperrten Bereichs wieder. Über die Begleitersymbole kannst du ihn dort auch rufen oder zurückschicken. Die gespeicherte Einstellung wird übernommen. Das Spiel kann bei Verwendung dieser Option abstürzen.",
                [UiTextKey.ReleaseNotesContextVisibility] = "Die Anzeige deines Begleiters in Zwischensequenzen und Kampfinhalten lässt sich getrennt einstellen. Beim Ausschalten wird der Begleiter ausgeblendet und bleibt gerufen. In Zwischensequenzen eines Kampfinhalts müssen beide Einstellungen aktiv sein.",
                [UiTextKey.ReleaseNotesNameplateSettings] = "Bei verwandelten Begleitern kannst du den Besitzernamen ausblenden und unabhängig davon den Namen des gewählten NPC anzeigen lassen. Beide Einstellungen gelten für alle drei Erscheinungsbilder des Aufzieh-Anführers.",
                [UiTextKey.ReleaseNotesGPoseGaze] = "In der Gruppenpose richten unterstützte verwandelte Begleiter Kopf und Augen zur Kamera, wenn du sie zur Kamera blicken lässt. Bei aktivierter Blickverfolgung folgen ihre Augen der Kamerabewegung.",
                [UiTextKey.ReleaseNotesSummonFade] = "Bei der normalen Beschwörung eines Begleiters folgt sein NPC-Erscheinungsbild nun dem Einblenden des Spiels.",
                [UiTextKey.ReleaseNotesTravelRecovery] = "Begleiter, die beim Teleportieren oder beim Gebietswechsel verschwinden, werden nach der Ankunft wieder angezeigt.",
                [UiTextKey.ReleaseNotesLeader] = "Beim Aufzieh-Anführer stehen nun Kan-E-Senna, Merlwyb und Raubahn als Erscheinungsbilder zur Auswahl.",
                [UiTextKey.ReleaseNotesPrishe] = "Die Prishe-Puppe wurde hinzugefügt. Nach dem Beschwören nimmt der Begleiter die Gestalt von Prishe an.",
                [UiTextKey.ReleaseNotesFootsteps] = "Unter Einstellungen > Schrittgeräusche kann zwischen Begleiter und NPC gewählt werden. Die Auswahl wird gespeichert und gilt ab dem nächsten Schritt, ohne erneute Beschwörung. Beide nutzen die Bodenkontakte der NPC-Animation; Bewegungstempo und Modellgröße bleiben unverändert.",
                [UiTextKey.ReleaseNotesMenu] = "Versionshinweise zur Menüleiste hinzugefügt.",
                [UiTextKey.ReleaseNotesBeta9] = "Die NPC-Umwandlung aktualisiert nun den zwischengespeicherten Modelltyp und die Audioeinstellungen zusammen mit dem Aussehen. Die ursprünglichen Werte bleiben für die bestehende Wiederherstellung erhalten.",
                [UiTextKey.ShowMinionsInRestrictedAreas] = "Begleiter auch in gesperrten Bereichen anzeigen",
                [UiTextKey.ShowMinionsInRestrictedAreasHelp] = "Zeigt deinen gerufenen Begleiter beim Betreten eines gesperrten Bereichs wieder an.\nDort kannst du ihn auch über die Begleitersymbole rufen oder zurückschicken.\nDas Spiel kann abstürzen.",
                [UiTextKey.ShowMinionsDuringCutscenes] = "Begleiter während Zwischensequenzen anzeigen",
                [UiTextKey.ShowMinionsDuringBattleContent] = "Begleiter in Kampfinhalten anzeigen",
                [UiTextKey.MinionContextVisibilityHelp] = "Beim Ausschalten bleibt dein Begleiter gerufen und wird ausgeblendet.\nIn Zwischensequenzen eines Kampfinhalts müssen beide Einstellungen aktiv sein.\nIn gesperrten Bereichen gilt auch die Einstellung für gesperrte Bereiche.",
                [UiTextKey.MinionContextVisibilityUnavailable] = "Die Anzeigeeinstellungen für Zwischensequenzen und Kampfinhalte konnten nicht angewendet werden.",
                [UiTextKey.Search] = "Begleiter oder NPC suchen",
                [UiTextKey.All] = "Alle",
                [UiTextKey.Human] = "Humanoid",
                [UiTextKey.AdultHuman] = "Erwachsener Humanoid",
                [UiTextKey.YoungHuman] = "Junger Humanoid",
                [UiTextKey.DemiHuman] = "Demi-Humanoid",
                [UiTextKey.Monster] = "Monster",
                [UiTextKey.CardView] = "Karten",
                [UiTextKey.ListView] = "Liste",
                [UiTextKey.Target] = "Ziel",
                [UiTextKey.ActiveMappings] = "{0} / {1} aktiv",
                [UiTextKey.VisibleMappings] = "{0} / {1} angezeigt",
                [UiTextKey.NoResults] = "Keine Zuordnungen entsprechen Suche und Filter.",
                [UiTextKey.EnableAll] = "Alle aktivieren",
                [UiTextKey.DisableAll] = "Alle deaktivieren",
                [UiTextKey.Enabled] = "Aktiviert",
                [UiTextKey.Disabled] = "Deaktiviert",
                [UiTextKey.NotOwned] = "Nicht im Besitz",
            }),
            [UiLanguage.French] = Translate(new Dictionary<UiTextKey, string>
            {
                [UiTextKey.Automatic] = "Automatique",
                [UiTextKey.English] = "Anglais",
                [UiTextKey.Japanese] = "Japonais",
                [UiTextKey.German] = "Allemand",
                [UiTextKey.French] = "Français",
                [UiTextKey.Settings] = "Paramètres",
                [UiTextKey.UiLanguage] = "Langue de l'interface",
                [UiTextKey.FootstepSound] = "Bruits de pas",
                [UiTextKey.MinionFootsteps] = "Mascotte",
                [UiTextKey.NpcFootsteps] = "PNJ",
                [UiTextKey.HideMinionOwnerName] = "Masquer le nom du propriétaire des mascottes transformées",
                [UiTextKey.UseNpcNameOnMinionNameplate] = "Afficher le nom du PNJ sur les mascottes transformées",
                [UiTextKey.ReleaseNotes] = "Notes de version",
                [UiTextKey.ReleaseNotesRestrictedAreaDisplay] = "L’ancienne option expérimentale s’appelle désormais Afficher les mascottes dans les zones interdites dans les paramètres. Une fois activée, elle réaffiche votre mascotte invoquée à l’entrée dans une zone interdite. Les icônes du jeu permettent aussi de l’y invoquer ou de la renvoyer. Votre réglage est conservé. L’utilisation de cette option peut faire planter le jeu.",
                [UiTextKey.ReleaseNotesContextVisibility] = "Vous pouvez régler séparément l’affichage de votre mascotte pendant les cinématiques et les contenus de combat. Désactiver une option masque la mascotte dans les situations concernées tout en la gardant invoquée. Les deux options doivent être activées pour l’afficher pendant une cinématique en contenu de combat.",
                [UiTextKey.ReleaseNotesNameplateSettings] = "Vous pouvez masquer le nom du propriétaire et choisir séparément d’afficher le nom du PNJ sur les mascottes transformées. Les deux options s’appliquent aux trois apparences du Dirigeant miniature.",
                [UiTextKey.ReleaseNotesGPoseGaze] = "En pose de groupe, les mascottes transformées compatibles tournent désormais la tête et les yeux vers l’objectif lorsque vous les orientez vers la caméra. Si le suivi du regard est activé, leurs yeux suivent les mouvements de la caméra.",
                [UiTextKey.ReleaseNotesSummonFade] = "Lors d’une invocation normale de mascotte, l’apparence du PNJ suit désormais le fondu d’apparition du jeu.",
                [UiTextKey.ReleaseNotesTravelRecovery] = "Les mascottes qui disparaissent pendant une téléportation ou un changement de zone réapparaissent à l’arrivée.",
                [UiTextKey.ReleaseNotesLeader] = "Le Dirigeant miniature peut désormais prendre l’apparence de Kan-E-Senna, de Merlwyb ou de Raubahn Aldynn.",
                [UiTextKey.ReleaseNotesPrishe] = "Ajout de la mascotte Prishe miniature. Elle prend l’apparence de Prishe après l’invocation.",
                [UiTextKey.ReleaseNotesFootsteps] = "Choisissez Mascotte ou PNJ dans Paramètres > Bruits de pas. Le choix est enregistré et s'applique dès le prochain pas, sans nouvelle invocation. Les deux utilisent les contacts au sol de l'animation du PNJ ; la vitesse et la taille du modèle restent inchangées.",
                [UiTextKey.ReleaseNotesMenu] = "Ajout des notes de version dans la barre de menus.",
                [UiTextKey.ReleaseNotesBeta9] = "La transformation en PNJ met désormais à jour le type de modèle en cache et les réglages audio avec l'apparence. Les valeurs d'origine sont conservées pour la restauration existante.",
                [UiTextKey.ShowMinionsInRestrictedAreas] = "Afficher les mascottes dans les zones interdites",
                [UiTextKey.ShowMinionsInRestrictedAreasHelp] = "Réaffiche votre mascotte invoquée quand vous entrez dans une zone interdite.\nLes icônes du jeu permettent aussi de l'invoquer ou de la renvoyer dans cette zone.\nLe jeu peut planter.",
                [UiTextKey.ShowMinionsDuringCutscenes] = "Afficher les mascottes pendant les cinématiques",
                [UiTextKey.ShowMinionsDuringBattleContent] = "Afficher les mascottes dans les contenus de combat",
                [UiTextKey.MinionContextVisibilityHelp] = "Désactivez ce réglage pour masquer votre mascotte en la gardant invoquée.\nLes cinématiques en contenu de combat nécessitent les deux réglages.\nLe réglage des zones interdites s’applique aussi dans ces zones.",
                [UiTextKey.MinionContextVisibilityUnavailable] = "Impossible d’appliquer les réglages d’affichage en cinématique et en combat.",
                [UiTextKey.Search] = "Rechercher une mascotte ou un PNJ",
                [UiTextKey.All] = "Tout",
                [UiTextKey.Human] = "Humanoïde",
                [UiTextKey.AdultHuman] = "Humanoïde adulte",
                [UiTextKey.YoungHuman] = "Jeune humanoïde",
                [UiTextKey.DemiHuman] = "Demi-humain",
                [UiTextKey.Monster] = "Monstre",
                [UiTextKey.CardView] = "Cartes",
                [UiTextKey.ListView] = "Liste",
                [UiTextKey.Target] = "Cible",
                [UiTextKey.ActiveMappings] = "{0} / {1} actifs",
                [UiTextKey.VisibleMappings] = "{0} / {1} affichés",
                [UiTextKey.NoResults] = "Aucune association ne correspond à la recherche et au filtre.",
                [UiTextKey.EnableAll] = "Tout activer",
                [UiTextKey.DisableAll] = "Tout désactiver",
                [UiTextKey.Enabled] = "Activé",
                [UiTextKey.Disabled] = "Désactivé",
                [UiTextKey.NotOwned] = "Non obtenue",
            }),
        };

    private static IReadOnlyDictionary<UiTextKey, string> Translate(
        IReadOnlyDictionary<UiTextKey, string> overrides)
        => English.ToDictionary(
            pair => pair.Key,
            pair => overrides.TryGetValue(pair.Key, out var value) ? value : pair.Value);
}
