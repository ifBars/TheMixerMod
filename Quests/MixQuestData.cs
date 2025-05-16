using System;
using System.Collections.Generic;
using System.Linq;
using S1API.DeadDrops;
using S1API.Products;
using S1API.Items;

namespace TheMixerMod.Quests
{
    [Serializable]
    public class MixQuestData
    {
        // Dead drop references
        public DeadDropInstance? DeliveryDeadDrop;
        public DeadDropInstance? PickupDeadDrop;
        
        // Multi-product information - NEW
        public List<ProductData> Products = new List<ProductData>();
        
        // Legacy product information for backward compatibility
        // Will be deprecated in future versions
        public string ProductId = "";
        public string ProductName = "";
        public int Quantity;
        
        // Packaging information
        public string? PackagingType; // e.g., "jar", "bag", "brick", null if unpackaged
        public int PackagedQuantity; // How many packages (e.g., jars) were provided
        public int ProductPerPackage; // How many product units per package (e.g., 5 per jar)
        
        // Cost and payment information
        public int Cost;
        public bool FeeRequested = false;
        public bool FeePaid = false;
        
        // Process tracking
        public bool InputDelivered = false;
        public bool ProcessStarted = false;
        public bool ProcessCompleted = false;
        public bool ProductPickedUp = false;
        public bool PickupNotificationSent = false; // Track if pickup notification has been sent
        
        // Timing information
        public DateTime StartTime;
        public DateTime FinishTime;
        
        // Quality information
        public float PurityBonus = 0.1f; // Default 10% purity bonus
        
        // Current state of the quest
        public MixQuestState State = MixQuestState.AwaitingDelivery;
        
        // Helper to check if multiple products are being used
        public bool HasMultipleProducts => Products.Count > 1;
        
        // Total quantity of all products
        public int TotalQuantity => Products.Count > 0 ? 
            Products.Sum(p => p.Quantity) : 
            Quantity; // Fall back to legacy field
            
        // Format a text-friendly list of product names (e.g., "meth, weed, and cocaine")
        public string GetProductNamesList()
        {
            if (Products.Count == 0)
                return ProductName; // Fall back to legacy field
                
            if (Products.Count == 1)
                return Products[0].Name;
                
            if (Products.Count == 2)
                return $"{Products[0].Name} and {Products[1].Name}";
                
            var names = new List<string>();
            for (int i = 0; i < Products.Count; i++)
            {
                if (i == Products.Count - 1)
                    names.Add($"and {Products[i].Name}");
                else
                    names.Add(Products[i].Name);
            }
            
            return string.Join(", ", names);
        }
    }
    
    // New class to store data for each product type
    [Serializable]
    public class ProductData
    {
        public string Id;
        public string Name;
        public int Quantity;
        public string? PackagingType;
        public int PackagedQuantity;
        public int ProductPerPackage;
        public ProductDefinition ImprovedProduct; // The improved version that will be delivered
        
        public ProductData(string id, string name, int quantity)
        {
            Id = id;
            Name = name;
            Quantity = quantity;
        }
        
        public ProductData(ProductInstance product, int quantity)
        {
            Id = product.Definition.ID;
            Name = product.Definition.Name;
            Quantity = quantity;
            
            if (product.IsPackaged)
            {
                PackagingType = product.AppliedPackaging.Name;
                PackagedQuantity = quantity;
                ProductPerPackage = product.AppliedPackaging.Quantity;
            }
        }
    }
    
    // States for the mixing quest process
    public enum MixQuestState
    {
        AwaitingDelivery,
        AwaitingPayment,
        Processing,
        ReadyForPickup,
        Completed,
        Failed
    }
} 