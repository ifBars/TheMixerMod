using System;
using System.Collections.Generic;
using UnityEngine;
using System.Collections;
using System.Linq;
using S1API.NPCs;
using S1API.GameTime;
using S1API.Leveling;
using S1API.Saveables;
using S1API.Products;
using S1API.Internal.Utils;
using S1API.DeadDrops;
using S1API.Items;
using S1API.Quests;
using S1API.Storages;
using TheMixerMod.Quests;
using MelonLoader;
using TheMixerMod.Utils;

namespace TheMixerMod.NPCs
{
    public class TheMixer : NPC
    {
        // Constructor using the base constructor with NPC parameters
        public TheMixer() : base("the_mixer", "The", "Mixer")
        {
            // Initialize data
            _mixerData = new MixerData();

            // S1API's NPC implementation handles initialization
            // We'll hook into the TimeManager OnDayPass event right away
            TimeManager.OnDayPass += CheckRankAndIntroduce;
            TimeManager.OnDayPass += CheckMixingJobs;

            // Store ourselves in the static reference for easy access
            Core.Mixer = this;

            IsInitialized = true;
        }

        public bool IsInitialized { get; private set; } = false;

        // Optional custom icon for the NPC
        protected override Sprite? NPCIcon => ResourceUtils.LoadSprite("mixer_icon.png");

        [SaveableField("MixerData")]
        public MixerData _mixerData = new MixerData();

        // Track the game day when each mixing job started
        [SaveableField("MixStartDays")]
        private Dictionary<string, int> _mixStartDays = new Dictionary<string, int>();

        // Intro conversation when player first meets The Mixer
        private static readonly (string message, string response)[] IntroTexts =
        {
            (
                "Hey there. I've been watching your moves for a while. Word is you're moving up in the world.",
                "Who are you exactly?"
            ),
            (
                "Call me The Mixer. I offer... mixing services. I can take your product and make it better, purer. More profitable.",
                "How does that work?"
            ),
            (
                "Simple. You provide the raw materials and a fee for my services. I'll work my magic and return a superior product. We'll use dead drops to keep things secure.",
                "I'm interested. How do we start?"
            ),
            (
                "When you have product you want mixed, shoot me a text. The more product you have, the better results I can deliver.",
                "I'll be in touch."
            )
        };

        private enum MixerState
        {
            Idle,
            AwaitingDropOff,
            AwaitingFee,
            Mixing,
            ReadyForPickup
        }

        private MixerState _state = MixerState.Idle;
        private DeadDropInstance _currentDeadDrop;
        private string _pendingProductId = null;
        private int _pendingQuantity = 0;
        private MixQuest _activeMixQuest;

        protected override void OnResponseLoaded(Response response)
        {
            switch (response.Label)
            {
                case "PROGRESS_INTRO":
                    response.OnTriggered = ProgressIntro;
                    break;
                case "START_MIXING":
                    response.OnTriggered = PlayerWantsToMix;
                    break;
                case "CHECK_STATUS":
                    response.OnTriggered = CheckMixStatus;
                    break;
            }
        }

        private void CheckRankAndIntroduce()
        {
            // Introduce The Mixer when player reaches Peddler rank and hasn't met him yet
            if (!IntroCompleted && LevelManager.Rank >= Rank.Peddler)
            {
                ProgressIntro();
            }
        }

        private void CheckMixingJobs()
        {
            MelonLogger.Msg($"[TheMixer] Checking mix jobs on day {(int)TimeManager.CurrentDay}");

            // Check if any active mix quest is completed based on game days passed
            if (_activeMixQuest != null && _activeMixQuest.State == MixQuestState.Processing)
            {
                string questKey = $"{_activeMixQuest.ProductId}_{_activeMixQuest.Quantity}";

                // If we haven't recorded the start day for this quest, do it now
                if (!_mixStartDays.ContainsKey(questKey))
                {
                    _mixStartDays[questKey] = (int)TimeManager.CurrentDay;
                    MelonLogger.Msg($"[TheMixer] Recorded start day {_mixStartDays[questKey]} for mix quest {questKey}");
                }

                // Calculate days passed since the job started with week rollover handling
                int currentDay = (int)TimeManager.CurrentDay;
                int startDay = _mixStartDays[questKey];
                int daysPassed = CalculateDaysPassed(startDay, currentDay);

                // Get required processing days
                int requiredDays = CalculateMixingDays(_activeMixQuest.ProductId, _activeMixQuest.Quantity);

                MelonLogger.Msg($"[TheMixer] Mix job {questKey} - Days passed: {daysPassed}, Required: {requiredDays}");

                // Check if enough days have passed
                if (daysPassed >= requiredDays)
                {
                    MelonLogger.Msg($"[TheMixer] Mix job complete - {daysPassed} days passed (required {requiredDays})");

                    // Processing is complete, set up for pickup
                    _activeMixQuest.CompleteProcessing();
                    _state = MixerState.ReadyForPickup;

                    // Clean up tracking
                    _mixStartDays.Remove(questKey);

                    // The notification about completion is now handled by the MixQuest.CompleteProcessing method
                    // to avoid duplicate messages
                }
            }

            // Also check any stored jobs in the mixer data
            foreach (var job in _mixerData.ActiveJobs.Where(j => !j.Completed && j.InputDelivered).ToList())
            {
                string jobKey = $"{job.ProductId}_{job.Quantity}";

                // If we haven't recorded the start day for this job, do it now
                if (!_mixStartDays.ContainsKey(jobKey))
                {
                    _mixStartDays[jobKey] = (int)TimeManager.CurrentDay;
                    MelonLogger.Msg($"[TheMixer] Recorded start day {_mixStartDays[jobKey]} for stored job {jobKey}");
                    continue; // Skip this iteration to give it time to process
                }

                // Calculate days passed since the job started with week rollover handling
                int currentDay = (int)TimeManager.CurrentDay;
                int startDay = _mixStartDays[jobKey];
                int daysPassed = CalculateDaysPassed(startDay, currentDay);

                // Calculate required days based on quantity
                int requiredDays = (int)Math.Ceiling(job.Quantity / 150.0f);
                requiredDays = Math.Max(1, (int)Math.Ceiling(requiredDays * (1 - TimeReduction)));

                MelonLogger.Msg($"[TheMixer] Stored job {jobKey} - Days passed: {daysPassed}, Required: {requiredDays}");

                // Check if enough days have passed
                if (daysPassed >= requiredDays)
                {
                    MelonLogger.Msg($"[TheMixer] Stored job complete - {daysPassed} days passed (required {requiredDays})");

                    job.Completed = true;

                    // Clean up tracking
                    _mixStartDays.Remove(jobKey);

                    // For stored jobs, we still need to send a notification since there's no associated Quest
                    string productName = job.ProductName;
                    if (string.IsNullOrEmpty(productName))
                    {
                        var productDef = ProductManager.DiscoveredProducts?.FirstOrDefault(p => p.ID == job.ProductId);
                        if (productDef != null)
                        {
                            productName = productDef.Name;
                        }
                        else
                        {
                            productName = job.ProductId;
                        }
                    }
                    
                    // Check if this is a packaged job
                    if (job.IsPackaged)
                    {
                        SendTextMessage($"Good news. I've finished mixing your {job.PackagedQuantity}x {job.PackagingType}{(job.PackagedQuantity > 1 ? "s" : "")} of {productName}. You can pick it up at the marked dead drop location.");
                    }
                    else
                    {
                        SendTextMessage($"Good news. I've finished mixing your {job.Quantity}x {productName}. You can pick it up at the marked dead drop location.");
                    }
                }
            }
        }

        // Helper method to calculate days passed with proper week rollover handling
        private int CalculateDaysPassed(int startDay, int currentDay)
        {
            // If current day is less than start day, it means we've rolled over to a new week
            if (currentDay < startDay)
            {
                // Add 7 days to account for the week rollover
                return (currentDay + 7) - startDay;
            }
            
            // Normal case - no rollover
            return currentDay - startDay;
        }

        private void ProgressIntro()
        {
            List<Response> responses = new List<Response>();
            if (!IntroCompleted)
            {
                responses.Add(new Response
                {
                    Label = "PROGRESS_INTRO",
                    Text = IntroTexts[_mixerData.IntroProgress].response,
                    OnTriggered = ProgressIntro
                });
            }
            else
            {
                // After intro, offer the mixing option
                responses.Add(new Response
                {
                    Label = "START_MIXING",
                    Text = "I want to drop off some product to be mixed.",
                    OnTriggered = PlayerWantsToMix
                });

                // Add a status check option if there's an active mix
                if (_activeMixQuest != null && _activeMixQuest.State != MixQuestState.Completed && _activeMixQuest.State != MixQuestState.Failed)
                {
                    responses.Add(new Response
                    {
                        Label = "CHECK_STATUS",
                        Text = "What's the status of my current mixing job?",
                        OnTriggered = CheckMixStatus
                    });
                }
            }
            SendTextMessage(IntroTexts[_mixerData.IntroProgress].message, responses.ToArray());
            _mixerData.IntroProgress++;
        }

        private void CheckMixStatus()
        {
            if (_activeMixQuest == null)
            {
                SendTextMessage("You don't have any active mixing jobs with me at the moment.");
                return;
            }

            switch (_activeMixQuest.State)
            {
                case MixQuestState.AwaitingDelivery:
                    SendTextMessage("I'm still waiting for you to drop off product at the marked dead drop. Let me know when you've done that.");
                    break;

                case MixQuestState.AwaitingPayment:
                    SendTextMessage($"I'm waiting for your payment of ${_activeMixQuest.Cost} at the dead drop. Once you pay, I'll start the mixing process.");
                    break;

                case MixQuestState.Processing:
                    TimeSpan remainingTime = _activeMixQuest.FinishTime - DateTime.Now;
                    if (remainingTime.TotalMinutes <= 0)
                    {
                        // Process is actually complete, but we haven't detected it yet
                        // Just report that it's almost done rather than triggering completion here
                        SendTextMessage("Your mix should be done any moment now. Check back soon.");
                    }
                    else
                    {
                        int days = (int)remainingTime.TotalDays;
                        if (days > 0)
                        {
                            SendTextMessage($"I'm still working on your mix. It should be ready in about {days} more day{(days > 1 ? "s" : "")}.");
                        }
                        else
                        {
                            int hours = (int)remainingTime.TotalHours;
                            if (hours > 0)
                            {
                                SendTextMessage($"I'm still working on your mix. It should be ready in about {hours} more hour{(hours > 1 ? "s" : "")}.");
                            }
                            else
                            {
                                int minutes = (int)remainingTime.TotalMinutes;
                                SendTextMessage($"I'm still working on your mix. It should be ready in about {Math.Max(1, minutes)} more minute{(minutes != 1 ? "s" : "")}.");
                            }
                        }
                    }
                    break;

                case MixQuestState.ReadyForPickup:
                    // Use the product's display name
                    string productName = _activeMixQuest.ProductName;
                    if (string.IsNullOrEmpty(productName))
                    {
                        // Fall back to getting the name from ProductManager
                        var productDef = ProductManager.DiscoveredProducts?.FirstOrDefault(p => p.ID == _activeMixQuest.ProductId);
                        if (productDef != null)
                        {
                            productName = productDef.Name;
                        }
                        else
                        {
                            productName = _activeMixQuest.ProductId;
                        }
                    }
                    
                    // Check if this was a packaged product
                    var mixData = _activeMixQuest.GetMixData();
                    if (mixData != null && !string.IsNullOrEmpty(mixData.PackagingType) && mixData.PackagedQuantity > 0)
                    {
                        SendTextMessage($"Your mix is ready! Go to the marked dead drop to pick up your {mixData.PackagedQuantity}x {mixData.PackagingType}{(mixData.PackagedQuantity > 1 ? "s" : "")} of refined {productName}.");
                    }
                    else
                    {
                        SendTextMessage($"Your mix is ready! Go to the marked dead drop to pick up your {_activeMixQuest.Quantity}x refined {productName}.");
                    }
                    break;

                case MixQuestState.Completed:
                    SendTextMessage("That mixing job is already completed. Let me know if you want to start a new one.");
                    break;

                case MixQuestState.Failed:
                    SendTextMessage("That mixing job failed. Let's try again with a new batch of product.");
                    break;
            }
        }

        private void PlayerWantsToMix()
        {
            // Check if we already have an active quest that's still in progress
            if (_activeMixQuest != null && 
                _activeMixQuest.State != MixQuestState.Completed && 
                _activeMixQuest.State != MixQuestState.Failed)
            {
                // Already have an active quest
                CheckMixStatus();
                return;
            }
            
            // If we have a completed or failed quest, or no quest at all, create a new one
            try
            {
                // Create a new mixing quest
                _activeMixQuest = MixQuest.CreateQuest();
                
                // Set up event handlers for the quest
                _activeMixQuest.OnProductDelivered += HandleProductDelivered;
                _activeMixQuest.OnFeeRequested += HandleFeeRequested;
                _activeMixQuest.OnFeePaid += HandleFeePaid;
                _activeMixQuest.OnProcessStarted += HandleProcessStarted;
                _activeMixQuest.OnProcessCompleted += HandleProcessCompleted;
                _activeMixQuest.OnProductPickedUp += HandleProductPickedUp;
                
                // Also hook static events
                MixQuest.OnMixCompleted += HandleMixCompleted;
                MixQuest.OnMixFailed += HandleMixFailed;
                
                // Setup the quest
                _activeMixQuest.Setup();
                
                // Update state
                _state = MixerState.AwaitingDropOff;
                
                // Send a message to the player
                SendTextMessage("I've set up a dead drop for you to deliver your product. Check your quest markers. I'll tell you the fee once I see what you've got.");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[TheMixer] Failed to create mixing quest: {ex.Message}");
                SendTextMessage("Something went wrong setting up the job. Let's try again later.");
            }
        }

        private void HandleProductDelivered(Dictionary<ItemInstance, int> itemsWithQuantities)
        {
            // Check for product items
            var productItems = itemsWithQuantities.Keys.OfType<ProductInstance>().ToList();
            if (productItems.Count == 0)
            {
                SendTextMessage("I need actual product to mix. Try again with some product.");
                return;
            }

            // Take the first product type for simplicity
            var firstProduct = productItems[0];
            _pendingProductId = firstProduct.Definition.ID;
            string productName = firstProduct.Definition.Name;

            // Get packaging information if available
            bool isPackaged = firstProduct.IsPackaged;
            int totalQuantity = 0;
            int packagedCount = 0;
            string packagingType = null;
            int productPerPackage = 1;

            if (isPackaged)
            {
                packagingType = firstProduct.AppliedPackaging.Name;
                productPerPackage = firstProduct.AppliedPackaging.Quantity;
                
                // Count only products with the same packaging
                foreach (var item in itemsWithQuantities)
                {
                    if (item.Key is ProductInstance product && 
                        product.IsPackaged &&
                        product.AppliedPackaging.Name == packagingType)
                    {
                        packagedCount += item.Value;
                        totalQuantity += item.Value * productPerPackage;
                    }
                }
                
                MelonLogger.Msg($"[TheMixer] Received {packagedCount}x {packagingType} of {productName}, totaling {totalQuantity} units");
            }
            else
            {
                // Calculate total quantity of unpackaged items
                totalQuantity = itemsWithQuantities.Where(kv => kv.Key is ProductInstance)
                                                 .Sum(kv => kv.Value);
            }

            _pendingQuantity = totalQuantity;

            // Update state
            _state = MixerState.AwaitingFee;

            // Make sure we have the correct fee from the quest
            int fee = 0;
            if (_activeMixQuest != null)
            {
                fee = _activeMixQuest.Cost;
                
                // Double-check that the fee was calculated properly
                if (fee <= 0)
                {
                    // Recalculate the fee if it's not set
                    fee = CalculateMixingCost(_pendingProductId, totalQuantity);
                    MelonLogger.Msg($"[TheMixer] Recalculated fee: ${fee} (quest fee was ${_activeMixQuest.Cost})");
                }
            }
            else
            {
                // Fallback if quest is null (shouldn't happen)
                fee = CalculateMixingCost(_pendingProductId, totalQuantity);
                MelonLogger.Warning($"[TheMixer] Active quest is null! Calculated fee directly: ${fee}");
            }

            // Send confirmation to player with appropriate message based on packaging
            if (isPackaged)
            {
                SendTextMessage($"I received your {packagedCount}x {packagingType}{(packagedCount > 1 ? "s" : "")} of {productName}. The processing fee will be ${fee}. Drop the money at the same dead drop location, and I'll get started.");
            }
            else
            {
                SendTextMessage($"I received your {totalQuantity}x {productName}. The processing fee will be ${fee}. Drop the money at the same dead drop location, and I'll get started.");
            }
        }

        private void HandleFeeRequested(MixQuest quest, int cost)
        {
            // Nothing special needed here as the fee request is handled internally in the quest
            MelonLogger.Msg($"[TheMixer] Fee of ${cost} requested for quest");
        }

        private void HandleFeePaid(MixQuest quest)
        {
            _state = MixerState.Mixing;

            // Get product display name
            string productName = quest.ProductId;
            var productDef = ProductManager.DiscoveredProducts?.FirstOrDefault(p => p.ID == quest.ProductId);
            if (productDef != null)
            {
                productName = productDef.Name;
            }

            // Create job entry for tracking
            var job = new MixJob
            {
                ProductId = quest.ProductId,
                ProductName = productName,
                Quantity = quest.Quantity,
                PurityLevel = quest.PurityBonus,
                Cost = quest.Cost,
                StartTime = DateTime.Now,
                FinishTime = DateTime.Now.AddDays(CalculateMixingDays(quest.ProductId, quest.Quantity)),
                InputDeadDrop = quest.DeliveryDropGUID,
                InputDelivered = true
            };

            // Get packaging info from the quest if available
            var mixData = quest.GetMixData();
            if (mixData != null && !string.IsNullOrEmpty(mixData.PackagingType) && mixData.PackagedQuantity > 0)
            {
                job.PackagingType = mixData.PackagingType;
                job.PackagedQuantity = mixData.PackagedQuantity;
                job.ProductPerPackage = mixData.ProductPerPackage;
            }

            // Record the start day for this job
            string questKey = $"{quest.ProductId}_{quest.Quantity}";
            int startDay = (int)TimeManager.CurrentDay;
            _mixStartDays[questKey] = startDay;

            // Add to active jobs for redundant tracking
            _mixerData.ActiveJobs.Add(job);

            // Calculate days needed and expected completion day
            int days = CalculateMixingDays(quest.ProductId, quest.Quantity);
            int expectedCompletionDay = (startDay + days) % 7;

            MelonLogger.Msg($"[TheMixer] Started job {questKey} on day {startDay}, will take {days} days, expected completion on day {expectedCompletionDay}");
        }

        private void HandleProcessStarted(MixQuest quest)
        {
            MelonLogger.Msg($"[TheMixer] Process started for {quest.Quantity}x {quest.ProductId}");
        }

        private void HandleProcessCompleted(MixQuest quest)
        {
            _state = MixerState.ReadyForPickup;
            MelonLogger.Msg($"[TheMixer] Process completed for {quest.Quantity}x {quest.ProductId}");
            
            // Find the product's display name from ProductManager
            string productName = quest.ProductId;
            var productDef = ProductManager.DiscoveredProducts?.FirstOrDefault(p => p.ID == quest.ProductId);
            if (productDef != null)
            {
                productName = productDef.Name;
            }

            // Log the pickup location
            if (quest.PickupDropGUID != null)
            {
                var pickupDrop = DeadDropManager.All.FirstOrDefault(d => d.GUID == quest.PickupDropGUID);
                if (pickupDrop != null)
                {
                    MelonLogger.Msg($"[TheMixer] Pickup location set at {pickupDrop.Position}");
                }
            }
        }

        private void HandleProductPickedUp(MixQuest quest)
        {
            _state = MixerState.Idle;
            
            // Send a message to the player offering to start another mix
            List<Response> responses = new List<Response>();
            responses.Add(new Response
            {
                Label = "START_MIXING",
                Text = "I want to drop off more product to be mixed.",
                OnTriggered = PlayerWantsToMix
            });
            
            SendTextMessage("I saw you picked up your product boss. It should be more potent than what you brought me. Let me know when you need more.", responses.ToArray());
        }

        private void HandleMixCompleted(MixQuest quest)
        {
            MelonLogger.Msg("[TheMixer] Mix quest completed! Cleaning up.");
            
            // Increase the Mixer's skill for successful completion
            IncrementSkillLevel();
            _state = MixerState.Idle;
            
            // Update active mix quest tracking
            _activeMixQuest = null;
            MixQuest.QuestActive = false;
            
            // Record the job for future reference
            var job = new MixJob
            {
                ProductId = quest.ProductId,
                ProductName = quest.ProductName,
                Quantity = quest.Quantity,
                PurityLevel = quest.PurityBonus,
                Cost = quest.Cost,
                StartTime = quest.FinishTime.AddDays(-1),
                FinishTime = quest.FinishTime,
                InputDelivered = true,
                Completed = true,
                Retrieved = true
            };
            _mixerData.ActiveJobs.Add(job);
        }

        private void HandleMixFailed(MixQuest quest)
        {
            _state = MixerState.Idle;
            
            // Unregister from static events when done
            MixQuest.OnMixCompleted -= HandleMixCompleted;
            MixQuest.OnMixFailed -= HandleMixFailed;

            MelonLogger.Msg($"[TheMixer] Mix quest failed for {quest?.ProductId}");

            // Method to reset the quest state when quest fails or is canceled
            ResetQuestState();
        }

        public int CalculateMixingCost(string productId, int quantity)
        {
            MelonLogger.Msg($"[TheMixer] DEBUG: Calculating mixing cost for Product ID: {productId}, Quantity: {quantity}");
            
            // Find the product
            var product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID == productId);

            if (product == null)
            {
                MelonLogger.Msg($"[TheMixer] DEBUG: Product not found in discovered products, using default cost of 100");
                return 100; // Default cost if product not found
            }

            MelonLogger.Msg($"[TheMixer] DEBUG: Found product: {product.Name}, Base Price: ${product.Price}");

            // Base cost is product value * quantity * 0.025
            int baseCost = (int)(product.Price * quantity * 0.025f);
            MelonLogger.Msg($"[TheMixer] DEBUG: Base cost calculation: ${product.Price} * {quantity} * 0.25 = ${baseCost}");

            // Apply skill-based discount
            int finalCost = (int)(baseCost * (1 - CostReduction));
            MelonLogger.Msg($"[TheMixer] DEBUG: Applied skill discount: ${baseCost} * (1 - {CostReduction}) = ${finalCost}");

            return finalCost;
        }

        // Updated to calculate days instead of hours
        public int CalculateMixingDays(string productId, int quantity)
        {
            MelonLogger.Msg($"[TheMixer] DEBUG: Calculating mixing days for Product ID: {productId}, Quantity: {quantity}");
            
            // 1 day per 500 raw product
            int baseDays = (int)Math.Ceiling(quantity / 500.0f);
            MelonLogger.Msg($"[TheMixer] DEBUG: Base days calculation: Ceiling({quantity} / 500) = {baseDays} days");

            // Apply skill-based time reduction
            int finalDays = Math.Max(1, (int)Math.Ceiling(baseDays * (1 - TimeReduction)));
            MelonLogger.Msg($"[TheMixer] DEBUG: Applied time reduction: Ceiling({baseDays} * (1 - {TimeReduction})) = {finalDays} days");
            
            return finalDays;
        }

        // This method remains for compatibility but now returns days * 24 to convert to hours
        public int CalculateMixingTime(string productId, int quantity)
        {
            // Convert days to hours (24 hours per day)
            return CalculateMixingDays(productId, quantity) * 24;
        }

        private bool IntroCompleted => _mixerData != null && _mixerData.IntroProgress >= IntroTexts.Length - 1;

        // Skill level properties
        public int SkillLevel => _mixerData.SkillLevel;
        public float PurityBonus => 0.1f + (SkillLevel * 0.05f); // Base 10% + 5% per level
        public float TimeReduction => Math.Min(0.5f, SkillLevel * 0.05f); // Up to 50% time reduction
        public float CostReduction => Math.Min(0.3f, SkillLevel * 0.03f); // Up to 30% cost reduction

        // Method to increase skill level after successful mix
        public void IncrementSkillLevel()
        {
            _mixerData.SkillLevel++;
        }

        // Method to reset the quest state when quest fails or is canceled
        public void ResetQuestState()
        {
            MelonLogger.Msg("[TheMixer] Resetting quest state");
            
            // Reset states
            _state = MixerState.Idle;
            _activeMixQuest = null;
            _pendingProductId = null;
            _pendingQuantity = 0;
            
            // Send options to start a new quest
            List<Response> responses = new List<Response>();
            responses.Add(new Response
            {
                Label = "START_MIXING",
                Text = "I want to drop off product to be mixed.",
                OnTriggered = PlayerWantsToMix
            });
            
            // Don't send a new message here as we already sent one from FailQuest
            // This just prepares the state for new interactions
        }

        // Add a public method to offer a new quest after failure
        public void OfferNewQuest()
        {
            MelonLogger.Msg("[TheMixer] Offering new quest after failure");
            
            // Make sure the state is reset
            if (_state != MixerState.Idle)
            {
                ResetQuestState();
            }
            
            // Send a message offering to try again
            List<Response> responses = new List<Response>();
            responses.Add(new Response
            {
                Label = "START_MIXING",
                Text = "I want to try again with different product.",
                OnTriggered = PlayerWantsToMix
            });
            
            SendTextMessage("I'm still available if you want to try mixing something else. Let me know when you're ready.", responses.ToArray());
        }
    }

    [Serializable]
    public class MixerData
    {
        public int IntroProgress { get; set; } = 0;
        public int SkillLevel { get; set; } = 1;
        public List<MixJob> ActiveJobs { get; set; } = new List<MixJob>();
    }

    [Serializable]
    public class MixJob
    {
        public string ProductId { get; set; }
        public string ProductName { get; set; }
        public int Quantity { get; set; }
        public float PurityLevel { get; set; }
        public int Cost { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime FinishTime { get; set; }
        public string InputDeadDrop { get; set; }
        public string OutputDeadDrop { get; set; }
        public bool InputDelivered { get; set; } = false;
        public bool Completed { get; set; } = false;
        public bool Retrieved { get; set; } = false;
        
        // Packaging information
        public string PackagingType { get; set; }
        public int PackagedQuantity { get; set; }
        public int ProductPerPackage { get; set; }
        
        // Helper property to determine if this is a packaged job
        public bool IsPackaged => !string.IsNullOrEmpty(PackagingType) && PackagedQuantity > 0;
    }
}