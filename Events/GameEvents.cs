using System;
using System.Collections.Generic;
using System.Linq;
using S1API.GameTime;
using S1API.NPCs;
using TheMixerMod.NPCs;
using S1API.DeadDrops;
using S1API.Products;
using TheMixerMod.Services;

namespace TheMixerMod.Events
{
    /// <summary>
    /// Handles game events related to The Mixer mod
    /// </summary>
    public class GameEvents
    {
        private readonly TheMixer _mixer;

        public GameEvents(TheMixer mixer)
        {
            _mixer = mixer;

            // Register for events
            TimeManager.OnDayPass += OnDayPass;

            // S1API doesn't have OnHourPass, so we'll just use OnDayPass for all time-based events
        }

        private void OnDayPass()
        {
            // Check for completed mixing jobs
            CheckCompletedJobs();
            UpdateActiveMixJobs();
        }

        private void CheckCompletedJobs()
        {
            // Get active jobs
            List<MixJob> completedJobs = new List<MixJob>();

            foreach (var job in _mixer._mixerData.ActiveJobs)
            {
                // If the job is not completed yet and input has been delivered
                if (job.InputDelivered && !job.Completed && DateTime.Now >= job.FinishTime)
                {
                    // Mark the job as completed
                    job.Completed = true;
                    completedJobs.Add(job);

                    // Get product name - use ProductName if available, otherwise get it from service
                    string productName = !string.IsNullOrEmpty(job.ProductName)
                        ? job.ProductName
                        : MixingService.GetProductNameById(job.ProductId);

                    // Notify the player via text message
                    _mixer.SendTextMessage($"Good news. Your refinement job for {job.Quantity}x {productName} is complete. I've placed the refined product at our agreed dead drop. Go pick it up within the next 24 hours.");

                    // Create the output dead drop
                    SetupOutputDeadDrop(job);
                }
            }

            // If any jobs were completed, there's a chance to increase The Mixer's skill
            if (completedJobs.Count > 0 && UnityEngine.Random.value < 0.3f)
            {
                _mixer.IncrementSkillLevel();
            }
        }

        private void UpdateActiveMixJobs()
        {
            // Update any time-sensitive job data
            foreach (var job in _mixer._mixerData.ActiveJobs)
            {
                // Implement any hour-specific logic here
            }
        }

        private void SetupOutputDeadDrop(MixJob job)
        {
            // This would set up the actual dead drop in the game
            // For now, we just set the property to a placeholder value
            job.OutputDeadDrop = "mixer_output_drop_" + UnityEngine.Random.Range(1, 10);
        }
    }
}