using System;
using System.Collections.Generic;
using System.Linq;
using S1API.GameTime;
using S1API.Products;
using S1API.Storages;
using TheMixerMod.NPCs;
using S1API.Items;

namespace TheMixerMod.Services
{
    public class MixingService
    {
        // Package type constants
        public const string PACKAGE_TYPE_BAGGIE = "Baggie";
        public const string PACKAGE_TYPE_JAR = "Jar";
        public const string PACKAGE_TYPE_BRICK = "Brick";

        // Product per package constants
        public const int PRODUCT_PER_BAGGIE = 1;
        public const int PRODUCT_PER_JAR = 5;
        public const int PRODUCT_PER_BRICK = 20;
        
        private static readonly List<string> DeadDropLocations = new List<string>
        {
            "Abandoned Warehouse",
            "City Park Bench #3",
            "Downtown Alley Dumpster",
            "Old Factory Lot",
            "Under Highway Bridge",
            "Vacant Lot",
            "Train Yard Container",
            "Gas Station Bathroom",
            "Construction Site Storage"
        };
        
        // Get a random dead drop from the list
        public static string GetRandomDeadDrop()
        {
            Random random = new Random();
            int index = random.Next(DeadDropLocations.Count);
            return DeadDropLocations[index];
        }
        
        // Calculate the cost for a mixing job based on product and quantity
        public static int CalculateMixingCost(string productId, int quantity, TheMixer mixer)
        {
            // In S1API, we need to use a different approach to get products
            // Currently ProductManager.GetProductById does not exist in S1API
            // We'll use DiscoveredProducts to find the right one
            var product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID == productId);
                
            if (product == null) return 0;
            
            // Base cost is product value * quantity * 0.025
            int baseCost = (int)(product.Price * quantity * 0.025f);
            
            // Apply skill-based discount
            return (int)(baseCost * (1 - mixer.CostReduction));
        }
        
        // Calculate the time needed to complete a mixing job
        public static int CalculateMixingTime(string productId, int quantity, TheMixer mixer)
        {
            // 1 day per 150 raw product
            int baseDays = (int)Math.Ceiling(quantity / 500.0f);
            
            // Apply skill-based time reduction
            int days = (int)Math.Ceiling(baseDays * (1 - mixer.TimeReduction));
            
            // Minimum 1 day
            return Math.Max(1, days);
        }
        
        // Start a new mixing job
        public static MixJob StartMixingJob(string productId, int quantity, TheMixer mixer)
        {
            // Create a new mixing job
            MixJob job = new MixJob
            {
                ProductId = productId,
                Quantity = quantity,
                PurityLevel = CalculatePurityIncrease(mixer),
                Cost = CalculateMixingCost(productId, quantity, mixer),
                StartTime = DateTime.Now, // Use DateTime since S1API TimeManager doesn't expose CurrentDateTime
                InputDeadDrop = GetRandomDeadDrop(),
                OutputDeadDrop = GetRandomDeadDrop()
            };
            
            // Calculate finish time
            int daysDuration = CalculateMixingTime(productId, quantity, mixer);
            job.FinishTime = job.StartTime.AddDays(daysDuration);
            
            // Add to mixer's active jobs
            mixer._mixerData.ActiveJobs.Add(job);
            
            return job;
        }
        
        // Start a new mixing job with packaging information
        public static MixJob StartPackagedMixingJob(string productId, string packagingType, int packagedQuantity, TheMixer mixer)
        {
            // Calculate total product quantity based on packaging
            int productsPerPackage = GetProductPerPackage(packagingType);
            int totalQuantity = packagedQuantity * productsPerPackage;
            
            // Create a new mixing job with packaging info
            MixJob job = new MixJob
            {
                ProductId = productId,
                Quantity = totalQuantity,
                PurityLevel = CalculatePurityIncrease(mixer),
                Cost = CalculateMixingCost(productId, totalQuantity, mixer),
                StartTime = DateTime.Now,
                InputDeadDrop = GetRandomDeadDrop(),
                OutputDeadDrop = GetRandomDeadDrop(),
                // Add packaging information
                PackagingType = packagingType,
                PackagedQuantity = packagedQuantity
            };
            
            // Calculate finish time
            int daysDuration = CalculateMixingTime(productId, totalQuantity, mixer);
            job.FinishTime = job.StartTime.AddDays(daysDuration);
            
            // Add to mixer's active jobs
            mixer._mixerData.ActiveJobs.Add(job);
            
            return job;
        }
        
        // Check if a job has been completed
        public static bool CheckJobCompletion(MixJob job)
        {
            if (job.Completed) return true;
            
            // Since TimeManager.CurrentDateTime is not available, we'll use system time for simulation
            // In a real implementation, this would use the game's time
            if (job.InputDelivered && DateTime.Now >= job.FinishTime)
            {
                job.Completed = true;
                return true;
            }
            
            return false;
        }
        
        // Calculate the purity increase for a product based on mixer's skill
        public static float CalculatePurityIncrease(TheMixer mixer)
        {
            // Base purity increase plus skill bonus
            return mixer.PurityBonus;
        }
        
        // Deliver the input product to a dead drop
        public static bool DeliverInputProduct(MixJob job, TheMixer mixer)
        {
            // Check if player has enough product
            var product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID == job.ProductId);
                
            if (product == null) return false;
            
            // In a real implementation, this would interact with the actual game storage
            // For now just simulate the success
            job.InputDelivered = true;
            
            return true;
        }
        
        // Retrieve the refined product from a dead drop
        public static bool RetrieveOutputProduct(MixJob job, TheMixer mixer)
        {
            // Check if job is completed but not retrieved
            if (!job.Completed || job.Retrieved) return false;
            
            // In a real implementation, this would add the product to the player's inventory
            // For now just simulate the success
            job.Retrieved = true;
            
            // Increase mixer's skill after successful job
            if (mixer.SkillLevel < 10) // Cap at level 10
            {
                mixer.IncrementSkillLevel();
            }
            
            return true;
        }
        
        // Get product name by ID
        public static string GetProductNameById(string productId)
        {
            var product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID == productId);
                
            return product?.Name ?? productId;
        }
        
        // Get the number of products per package based on package type
        public static int GetProductPerPackage(string packageType)
        {
            if (string.IsNullOrEmpty(packageType)) return 1;
            
            // Use standard values based on package type
            if (packageType.Contains(PACKAGE_TYPE_BAGGIE, StringComparison.OrdinalIgnoreCase))
            {
                return PRODUCT_PER_BAGGIE;
            }
            else if (packageType.Contains(PACKAGE_TYPE_JAR, StringComparison.OrdinalIgnoreCase))
            {
                return PRODUCT_PER_JAR;
            }
            else if (packageType.Contains(PACKAGE_TYPE_BRICK, StringComparison.OrdinalIgnoreCase))
            {
                return PRODUCT_PER_BRICK;
            }
            
            // Try to find the packaging definition by name as a fallback
            try
            {
                var packagingDef = ItemManager.GetItemDefinition(packageType.ToLower()) as PackagingDefinition;
                if (packagingDef != null)
                {
                    return packagingDef.Quantity;
                }
            }
            catch (Exception)
            {
                // Ignore errors if definition not found
            }
            
            // Default to 1 if unknown
            return 1;
        }
    }
} 