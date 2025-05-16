using MelonLoader;
using System;
using System.Collections;
using UnityEngine;
using S1API;
using S1API.NPCs;
using S1API.Quests;
using S1API.GameTime;
using S1API.Products;
using S1API.Items;
using TheMixerMod.Events;
using TheMixerMod.NPCs;
using TheMixerMod.Utils;
using TheMixerMod.Quests;
using System.Collections.Generic;
using System.Linq;

[assembly: MelonInfo(typeof(TheMixerMod.Core), "TheMixer", "1.0.0", "Bars", null)]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace TheMixerMod
{
    public class Core : MelonMod
    {
        public static Core Instance { get; private set; }
        private GameEvents _gameEvents;

        // Static reference to The Mixer NPC
        private static TheMixer _mixer;
        public static TheMixer Mixer
        {
            get
            {
                if (_mixer == null)
                {
                    MelonLogger.Msg("[TheMixer] DEBUG: Core.Mixer was accessed but is NULL.");
                }
                return _mixer;
            }
            internal set
            {
                _mixer = value;
                MelonLogger.Msg($"[TheMixer] DEBUG: Core.Mixer was set to {(value != null ? "a valid instance" : "NULL")}");
            }
        }

        // Timer for periodic checks (since we don't have OnHourPass)
        private float _checkTimer = 0f;
        private const float CHECK_INTERVAL = 60f; // Check every minute in real-time

        // Keep track of active quests
        private static List<MixQuest> _activeQuests = new List<MixQuest>();

        public override void OnInitializeMelon()
        {
            Instance = this;
            LoggerInstance.Msg("The Mixer mod is initializing...");

            // Create/extract necessary resources
            ResourceUtils.CreateDefaultResources();

            // Register for TimeManager events - needed for mix processing
            TimeManager.OnDayPass += OnDayPass;

            // Register quest completion events
            MixQuest.OnQuestCompleted += OnQuestCompleted;

            // Log packaging info for reference
            // LogPackagingInfo();
            
            // Log raw product info for reference
            // LogRawProductInfo();

            LoggerInstance.Msg("The Mixer mod initialized successfully!");
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            // Check if it's the main game scene
            if (sceneName == "Main")
            {
                LoggerInstance.Msg("Main scene loaded, initializing game events...");
                MelonCoroutines.Start(InitializeGameEvents());
            }
        }

        public override void OnUpdate()
        {
            // Use Update to periodically check (since OnHourPass doesn't exist)
            _checkTimer += Time.deltaTime;
            if (_checkTimer >= CHECK_INTERVAL)
            {
                _checkTimer = 0f;
                CheckActiveQuests();
            }
        }

        public override void OnApplicationQuit()
        {
            // Clean up event handlers
            TimeManager.OnDayPass -= OnDayPass;
            MixQuest.OnQuestCompleted -= OnQuestCompleted;
            MixQuest.OnMixCompleted -= OnMixQuestCompleted;
            MixQuest.OnMixFailed -= OnMixQuestFailed;

            LoggerInstance.Msg("The Mixer mod cleaned up on application quit");
        }

        private IEnumerator InitializeGameEvents()
        {
            // Wait a bit to ensure all NPCs are fully initialized
            yield return new WaitForSeconds(2f);

            if (Mixer != null)
            {
                // Initialize game events with our mixer instance
                _gameEvents = new GameEvents(Mixer);
                LoggerInstance.Msg("Game events initialized!");

                // Hook up MixQuest events
                MixQuest.OnMixCompleted += OnMixQuestCompleted;
                MixQuest.OnMixFailed += OnMixQuestFailed;
            }
            else
            {
                LoggerInstance.Error("Failed to get The Mixer NPC! Game events not initialized.");
            }

            // LogAllProducts();
        }

        private void OnMixQuestCompleted(MixQuest quest)
        {
            LoggerInstance.Msg($"Mix quest completed successfully! Product: {quest.ProductId}, Quantity: {quest.Quantity}");

            // Remove from active quests so a new one can be started
            _activeQuests.Remove(quest);

            // Reset static quest active flag to allow new quests to be created
            // Note: This is also handled in CompleteQuest method, but we do it here as well for safety
            MixQuest.QuestActive = false;
        }

        private void OnMixQuestFailed(MixQuest quest)
        {
            LoggerInstance.Warning($"Mix quest failed! Product: {quest?.ProductId}");
            _activeQuests.Remove(quest);
        }

        private void OnQuestCompleted()
        {
            LoggerInstance.Msg("Quest completed event received");
        }

        private void OnDayPass()
        {
            // Update any active quests if needed
            CheckActiveQuests();
        }

        private void CheckActiveQuests()
        {
            // This method could proactively check any active mixing quests
            // Currently, the actual checking is done by the mixer NPC and the quest itself
            if (Mixer != null && MixQuest.QuestActive)
            {
                // The Mixer's CheckMixingJobs handles the job updates
                MelonLogger.Msg("Periodic quest check - active mixing quest exists");
            }
        }

        private void LogPackagingInfo()
        {
            LoggerInstance.Msg("Packaging Configuration in TheMixerMod:");
            
            // Simply list the standard packaging types
            LoggerInstance.Msg($"Baggie: Contains 1 product unit");
            LoggerInstance.Msg($"Jar: Contains 5 product units");
            LoggerInstance.Msg($"Brick: Contains 20 product units");
            
            // Try to find some known packaging to verify
            try 
            {
                string[] packagingIds = new[] { "baggie", "jar", "brick" };
                foreach (var id in packagingIds)
                {
                    try
                    {
                        var def = ItemManager.GetItemDefinition(id);
                        if (def is PackagingDefinition packagingDef)
                        {
                            LoggerInstance.Msg($"Found packaging definition: {packagingDef.Name} (Quantity: {packagingDef.Quantity})");
                        }
                    }
                    catch
                    {
                        // Ignore errors for individual items
                    }
                }
            }
            catch (Exception ex)
            {
                LoggerInstance.Warning($"Error checking packaging definitions: {ex.Message}");
            }
        }

        // Log information about raw products that can be mixed
        private void LogRawProductInfo()
        {
            LoggerInstance.Msg("Raw Product Configuration in TheMixerMod:");
            LoggerInstance.Msg("The following raw products can be mixed:");
            
            string[] rawProductIds = new[] { "ogkush", "sourdiesel", "greencrack", "granddaddypurple", "meth", "cocaine" };
            
            // Group products by type
            LoggerInstance.Msg("Weed Products: ogkush, sourdiesel, greencrack, granddaddypurple");
            LoggerInstance.Msg("Meth Products: meth");
            LoggerInstance.Msg("Cocaine Products: cocaine");
        }

        // New method to log all discovered products
        public void LogAllProducts()
        {
            LoggerInstance.Msg("[TheMixer] Logging all discovered products...");
            ProductLogger.LogAllDiscoveredProducts();
            LoggerInstance.Msg("[TheMixer] Finished logging all products.");
        }
    }
}