using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The new-campaign screen (UI Toolkit: Assets/UI/Campaign): the campaign's name and what a run is, and how the squad
    /// starts (default or random loadouts), the tutorial, and the Controls screen. It only shows and reports: CampaignScreens
    /// shows it while CampaignFlow is on CampaignScreen.NewCampaign and acts on the choice.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class NewCampaignView : MonoBehaviour
    {
        public event System.Action<LoadoutStart> StartChosen;
        public event System.Action TutorialChosen;
        public event System.Action ControlsChosen;

        private VisualElement backdrop;
        private Label title, intro, question;
        private Button defaultButton, randomButton, tutorialButton, controlsButton;
        private bool shown;

        private void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            backdrop = root.Q("backdrop");
            title = root.Q<Label>("title");
            intro = root.Q<Label>("intro");
            question = root.Q<Label>("question");
            defaultButton = root.Q<Button>("defaultButton");
            randomButton = root.Q<Button>("randomButton");
            tutorialButton = root.Q<Button>("tutorialButton");
            controlsButton = root.Q<Button>("controlsButton");
            defaultButton.clicked += () => { if (StartChosen != null) StartChosen(LoadoutStart.Default); };
            randomButton.clicked += () => { if (StartChosen != null) StartChosen(LoadoutStart.Random); };
            tutorialButton.clicked += () => { if (TutorialChosen != null) TutorialChosen(); };
            controlsButton.clicked += () => { if (ControlsChosen != null) ControlsChosen(); };
            shown = true;
            Show(false);
        }

        /// <summary>
        /// Show it (or hide it), with the campaign's words: its name, how many missions, which start is recommended, and the
        /// tutorial's button ('tutorialDescription' null: there is none; 'tutorialPlayed': no "start here" mark).
        /// </summary>
        public void Show(bool show, CampaignDefinition campaign = null, ProgressionConfig config = null, string tutorialDescription = null, bool tutorialPlayed = true)
        {
            if (backdrop == null) return;
            if (show && !shown && campaign != null)   // its words, as it comes up
            {
                title.text = campaign.DisplayName;
                intro.text = GameText.Format("campaign.intro", "Welcome to Apotheom pre-alpha. This game currently plays as a roguelike run of {0} generated missions, but expect the level structure to be tweaked and changed throughout development.", campaign.MissionCount);
                question.text = GameText.Get("campaign.start_question", "How does the squad start?");
                string recommended = GameText.Get("campaign.recommended", "  (recommended)");
                defaultButton.text = GameText.Get("campaign.default_loadouts", "Default loadouts") + (config != null && config.DefaultStart == LoadoutStart.Default ? recommended : "");
                randomButton.text = GameText.Get("campaign.random_loadouts", "Random loadouts") + (config != null && config.DefaultStart == LoadoutStart.Random ? recommended : "");
                tutorialButton.EnableInClassList("hidden", tutorialDescription == null);
                tutorialButton.text = GameText.Get("campaign.tutorial", "Play the tutorial") + (!tutorialPlayed ? GameText.Get("campaign.tutorial_new", "  (new players start here)") : "");
                tutorialButton.tooltip = tutorialDescription ?? "";
                controlsButton.text = GameText.Get("campaign.controls", "Controls");
            }
            if (show == shown) return;
            shown = show;
            backdrop.EnableInClassList("hidden", !show);
            if (show) defaultButton.schedule.Execute(() => defaultButton.Focus());   // a gamepad can navigate from here
        }
    }
}
