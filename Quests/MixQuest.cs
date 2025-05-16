using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using MelonLoader;
using S1API.DeadDrops;
using S1API.Quests;
using S1API.Storages;
using S1API.Items;
using S1API.Products;
using S1API.Saveables;
using S1API.Money;
using S1API.GameTime;
using TheMixerMod.NPCs;
using TheMixerMod.Utils;

namespace TheMixerMod.Quests
{
    public class MixQuest : Quest
    {
        // Static fields for tracking quest state
        public static bool QuestActive = false;

        // Static events that can be used by other components
        public static event Action<MixQuest> OnMixCompleted;
        public static event Action<MixQuest> OnMixFailed;
        public static event Action OnQuestCompleted;

        // Event for notifying when items are added to the dead drop
        public event Action<Dictionary<ItemInstance, int>> OnProductDelivered;
        public event Action<MixQuest, int> OnFeeRequested;
        public event Action<MixQuest> OnFeePaid;
        public event Action<MixQuest> OnProcessStarted;
        public event Action<MixQuest> OnProcessCompleted;
        public event Action<MixQuest> OnProductPickedUp;

        // Quest data for storing necessary information
        [SaveableField("MixData")]
        private MixQuestData _mixData = new MixQuestData();

        // Reference to TheMixer NPC
        private TheMixerMod.NPCs.TheMixer _mixer;

        // Quest entries for the various phases
        private QuestEntry? _deliveryEntry;
        private QuestEntry? _paymentEntry;
        private QuestEntry? _waitingEntry;
        private QuestEntry? _pickupEntry;

        // Track processing in game days
        private int _startDay = -1;
        private int _requiredDays = 0;

        // Required override properties
        protected override string Title => _mixData.HasMultipleProducts ?
            "Mixed Product Refinement" :
            "Product Refinement";

        protected override string Description => _mixData.HasMultipleProducts ?
            $"Refine {_mixData.GetProductNamesList()} with The Mixer." :
            $"Refine {(_mixData.ProductName != null ? _mixData.ProductName : "raw product")} with The Mixer.";
        protected override Sprite? QuestIcon => ResourceUtils.LoadSprite("mixer_icon.png");

        // Public properties to access quest data
        public string DeliveryDropGUID => _mixData.DeliveryDeadDrop?.GUID;
        public string PickupDropGUID => _mixData.PickupDeadDrop?.GUID;
        public MixQuestState State => _mixData.State;
        public string ProductId => _mixData.ProductId;
        public string ProductName => _mixData.ProductName;
        public int Quantity => _mixData.Quantity;
        public int Cost => _mixData.Cost;
        public DateTime FinishTime => _mixData.FinishTime;
        public float PurityBonus => _mixData.PurityBonus;
        public int StartDay => _startDay;
        public int RequiredDays => _requiredDays;

        // Public method to access packaging data
        public MixQuestData GetMixData() => _mixData;

        // Add this field to track pickup reminders with the class fields at the top
        private bool _pickupReminderSent = false;

        // Package type constants
        private const string PACKAGE_TYPE_BAGGIE = "Baggie";
        private const string PACKAGE_TYPE_JAR = "Jar";
        private const string PACKAGE_TYPE_BRICK = "Brick";

        // Product per package constants
        private const int PRODUCT_PER_BAGGIE = 1;
        private const int PRODUCT_PER_JAR = 5;
        private const int PRODUCT_PER_BRICK = 20;

        // Define the list of base products at the class level (for backwards compatibility)
        // This now just references the list in ProductValidator
        private static readonly string[] BaseProducts = new string[]
        {
            "ogkush",
            "granddaddypurple",
            "sourdiesel",
            "greencrack",
            "meth",
            "cocaine"
        };

        // Factory method to create a properly registered quest instance
        public static MixQuest CreateQuest()
        {
            // Ensure we can create a new quest - check that any previous quest is properly cleaned up
            if (QuestActive)
            {
                MelonLogger.Warning("[MixQuest] Attempted to create a new quest while one is already active. Forcing reset.");
                QuestActive = false;
            }

            MelonLogger.Msg("[MixQuest] Creating new quest via QuestManager");
            var quest = QuestManager.CreateQuest<MixQuest>() as MixQuest;

            if (quest != null)
            {
                QuestActive = true;
            }

            return quest;
        }

        public MixQuest()
        {
            _mixer = Core.Mixer;
            MelonLogger.Msg($"[MixQuest] DEBUG: Constructor - _mixer reference is {(_mixer != null ? "initialized" : "NULL")}");

            // Initialize a new mix data instance explicitly with proper Products initialization
            _mixData = new MixQuestData();
            if (_mixData.Products == null)
            {
                MelonLogger.Msg("[MixQuest] Products list was null, initializing new list");
                _mixData.Products = new List<ProductData>();
            }

            // Reset state for new quest
            _mixData.State = MixQuestState.AwaitingDelivery;
            _startDay = -1;
            _requiredDays = 0;
            _pickupReminderSent = false;

            // Initialize quest entries
            _deliveryEntry = null;
            _paymentEntry = null;
            _waitingEntry = null;
            _pickupEntry = null;

            // Subscribe to day change events to check for completion
            TimeManager.OnDayPass += CheckCompletionOnDayPass;
            TimeManager.OnDayPass += CheckForPickupReminder;

            MelonLogger.Msg("[MixQuest] New quest instance created");
        }

        private void CheckCompletionOnDayPass()
        {
            // Don't process if quest is already completed or failed
            if (_mixData.State != MixQuestState.Processing || _startDay < 0 ||
                _mixData.State == MixQuestState.Completed || _mixData.State == MixQuestState.Failed)
            {
                return;
            }

            // Calculate days passed with week rollover handling
            int currentDay = (int)TimeManager.CurrentDay;
            int daysPassed = CalculateDaysPassed(_startDay, currentDay);

            MelonLogger.Msg($"[MixQuest] Day passed: Current day {currentDay}, Started {_startDay}, Days passed {daysPassed}, Required {_requiredDays}");

            // Update the waiting entry text to show progress
            if (_waitingEntry != null)
            {
                int daysLeft = Math.Max(0, _requiredDays - daysPassed);
                string waitingText = _mixData.HasMultipleProducts ?
                    $"Wait for The Mixer to refine your {_mixData.GetProductNamesList()} (ready in {daysLeft} day{(daysLeft != 1 ? "s" : "")})" :
                    $"Wait for The Mixer to refine your {_mixData.ProductName} (ready in {daysLeft} day{(daysLeft != 1 ? "s" : "")})";

                _waitingEntry.Title = waitingText;
            }

            // Check if we've processed long enough
            if (daysPassed >= _requiredDays)
            {
                MelonLogger.Msg($"[MixQuest] Processing complete after {daysPassed} days (required {_requiredDays})");
                CompleteProcessing();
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

        // Setup for initial product delivery phase
        public void Setup()
        {
            try
            {
                // Create a random dead drop for delivery
                _mixData.DeliveryDeadDrop = DeadDropManager.All.OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();

                if (_mixData.DeliveryDeadDrop == null)
                {
                    throw new Exception("No dead drops available in the scene");
                }

                // Hook into the storage events
                _mixData.DeliveryDeadDrop.Storage.OnClosed += CheckDeadDropContents;

                // Add objective marker
                _deliveryEntry = AddEntry("Deliver raw product to the dead drop", _mixData.DeliveryDeadDrop.Position);
                _deliveryEntry.Begin();

                // Set the initial state
                _mixData.State = MixQuestState.AwaitingDelivery;

                // Start tracking the quest
                Begin();

                MelonLogger.Msg($"[MixQuest] Set up mix quest with delivery drop at {_mixData.DeliveryDeadDrop.Position}");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Failed to setup quest: {ex.Message}\n{ex.StackTrace}");
                FailQuest($"Failed to setup quest: {ex.Message}");
                throw;
            }
        }

        // Check for products in the dead drop
        private void CheckDeadDropContents()
        {
            if (_mixData.DeliveryDeadDrop == null) return;

            // Handle different quest states
            switch (_mixData.State)
            {
                case MixQuestState.AwaitingDelivery:
                    CheckForProducts();
                    break;
                case MixQuestState.AwaitingPayment:
                    CheckForPayment();
                    break;
                default:
                    // For other states, we don't need to check the drop contents
                    break;
            }
        }

        // Check for products in the dead drop when awaiting delivery
        private void CheckForProducts()
        {
            MelonLogger.Msg($"[MixQuest] Checking dead drop contents for products");

            // Ensure _mixData is properly initialized
            if (_mixData == null)
            {
                MelonLogger.Error("[MixQuest] ERROR: _mixData is null in CheckForProducts!");
                _mixData = new MixQuestData();
            }

            // Ensure Products collection is initialized
            if (_mixData.Products == null)
            {
                MelonLogger.Msg("[MixQuest] Products list was null in CheckForProducts, initializing new list");
                _mixData.Products = new List<ProductData>();
            }
            else
            {
                // Clear any existing products to start fresh
                _mixData.Products.Clear();
                MelonLogger.Msg("[MixQuest] Cleared existing products list");
            }

            if (_mixData.DeliveryDeadDrop?.Storage == null)
            {
                MelonLogger.Error("[MixQuest] DeliveryDeadDrop or Storage is null!");
                return;
            }

            // Log all items in the drop for debugging
            var slots = _mixData.DeliveryDeadDrop.Storage.Slots;
            MelonLogger.Msg($"[MixQuest] Dead drop contains {slots.Length} slots");
            foreach (var slot in slots)
            {
                if (slot.ItemInstance != null)
                {
                    MelonLogger.Msg($"[MixQuest] Slot contains: {slot.ItemInstance.Definition.Name} (ID: {slot.ItemInstance.Definition.ID}), Quantity: {slot.Quantity}");
                }
            }

            // Use ProductValidator to validate products in the dead drop
            var productsByType = ProductValidator.ValidateDeadDropProducts(_mixData.DeliveryDeadDrop);

            // Log validated products
            ProductValidator.LogValidatedProducts(productsByType, "[MixQuest]");

            // Dictionary to track product instances and their quantities for event invocation
            Dictionary<ItemInstance, int> deliveredProducts = new Dictionary<ItemInstance, int>();
            int totalProductQuantity = 0;

            // Check if there are any raw products in the drop
            bool anyRawProducts = false;
            foreach (var slot in slots)
            {
                if (slot.ItemInstance is ProductInstance product && ProductValidator.IsValidRawProduct(product))
                {
                    anyRawProducts = true;
                    break;
                }
            }

            // If no valid products found after validation, return early with appropriate message
            if (productsByType.Count == 0)
            {
                MelonLogger.Msg("[MixQuest] No valid improvable products found in dead drop");

                if (_mixer != null)
                {
                    if (!anyRawProducts)
                    {
                        _mixer.SendTextMessage("I need one of the raw product types I can work with: OG Kush, Sour Diesel, Green Crack, Granddaddy Purple, Meth, or Cocaine. Please drop off a raw product I can improve.");
                    }
                    else
                    {
                        _mixer.SendTextMessage("I can't improve any of the products you've dropped off. Either they're already the highest quality version available, or there's no improved version I can make. Try bringing me a basic raw product like OG Kush, Meth, or Cocaine.");
                    }
                }
                return;
            }

            // Build up the deliveredProducts dictionary and calculate total quantity
            foreach (var typeEntry in productsByType)
            {
                foreach (var (instance, quantity) in typeEntry.Value)
                {
                    // Calculate product units based on packaging
                    int productQuantity = instance.IsPackaged ?
                        quantity * instance.AppliedPackaging.Quantity :
                        quantity;

                    // Track total product units
                    totalProductQuantity += productQuantity;

                    // Add to delivered products for event
                    deliveredProducts[instance] = quantity;

                    // Log packaging information for debugging
                    if (instance.IsPackaged)
                    {
                        MelonLogger.Msg($"[MixQuest] Packaging info: {instance.AppliedPackaging.Name}, contains {instance.AppliedPackaging.Quantity} units, slot quantity: {quantity}");
                    }
                }
            }

            MelonLogger.Msg($"[MixQuest] Found {productsByType.Count} different product types with total quantity: {totalProductQuantity}");

            // Create product data for each type of product
            _mixData.Products.Clear(); // Clear any existing products
            bool canProcessAllProducts = true; // Flag to track if all products can be processed

            MelonLogger.Msg($"[MixQuest] DEBUG: Starting product processing with {productsByType.Count} product types");

            foreach (var productType in productsByType)
            {
                Type type = productType.Key;
                var instances = productType.Value;

                MelonLogger.Msg($"[MixQuest] DEBUG: Processing product type {type.Name} with {instances.Count} instances");

                // Get the first product of this type as a reference
                var firstProduct = instances[0].Instance;
                var productDef = firstProduct.Definition;

                // Special handling if productDef is null but we know the type
                if (productDef == null)
                {
                    MelonLogger.Error($"[MixQuest] Product definition is null for {type.Name}, attempting to find it manually");

                    // If we know it's a MethDefinition, try to find Meth directly
                    if (type == typeof(MethDefinition))
                    {
                        productDef = ProductManager.DiscoveredProducts.FirstOrDefault(p =>
                            p is MethDefinition);

                        if (productDef != null)
                        {
                            MelonLogger.Msg($"[MixQuest] Successfully found Meth definition: {productDef.Name} (ID: {productDef.ID})");
                        }
                    }
                    // Add similar handling for other known product types
                    else if (type == typeof(WeedDefinition))
                    {
                        productDef = ProductManager.DiscoveredProducts.FirstOrDefault(p =>
                            p is WeedDefinition);

                        if (productDef != null)
                        {
                            MelonLogger.Msg($"[MixQuest] Successfully found Weed definition: {productDef.Name} (ID: {productDef.ID})");
                        }
                    }
                    else if (type == typeof(CocaineDefinition))
                    {
                        productDef = ProductManager.DiscoveredProducts.FirstOrDefault(p =>
                            p is CocaineDefinition);

                        if (productDef != null)
                        {
                            MelonLogger.Msg($"[MixQuest] Successfully found Cocaine definition: {productDef.Name} (ID: {productDef.ID})");
                        }
                    }
                }

                MelonLogger.Msg($"[MixQuest] DEBUG: Reference product: {productDef?.Name ?? "NULL"} (ID: {productDef?.ID ?? "NULL"})");

                if (productDef != null)
                {
                    // Calculate total quantity for this product type
                    int typeQuantity = 0;
                    string typePackagingType = null;
                    int typePackagedQuantity = 0;
                    int typeProductPerPackage = 0;

                    MelonLogger.Msg($"[MixQuest] DEBUG: Calculating quantities for {instances.Count} instances of {productDef.Name}");

                    foreach (var (instance, quantity) in instances)
                    {
                        if (instance.IsPackaged)
                        {
                            // Log to debug packaging
                            MelonLogger.Msg($"[MixQuest] Processing packaged product: {instance.Definition.Name}, packaging: {instance.AppliedPackaging.Name}, quantity: {quantity}, units per package: {instance.AppliedPackaging.Quantity}");

                            // If we haven't set packaging info yet, record it
                            if (typePackagingType == null)
                            {
                                typePackagingType = instance.AppliedPackaging.Name;
                                typeProductPerPackage = instance.AppliedPackaging.Quantity;
                                MelonLogger.Msg($"[MixQuest] Set packaging info: {typePackagingType}, units per package: {typeProductPerPackage}");
                            }

                            // Accept packaging type regardless of case (Brick vs brick)
                            if (instance.AppliedPackaging.Name.Equals(typePackagingType, StringComparison.OrdinalIgnoreCase) ||
                                instance.AppliedPackaging.Name.Replace(" ", "").Equals(typePackagingType.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                            {
                                typePackagedQuantity += quantity;
                                typeQuantity += quantity * instance.AppliedPackaging.Quantity;
                                MelonLogger.Msg($"[MixQuest] Added {quantity} {typePackagingType}(s) containing {quantity * instance.AppliedPackaging.Quantity} units, total now: {typeQuantity}");
                            }
                            else
                            {
                                MelonLogger.Warning($"[MixQuest] Product packaging mismatch: Expected {typePackagingType}, got {instance.AppliedPackaging.Name}");
                                // Include it anyway to avoid losing product
                                typePackagedQuantity += quantity;
                                typeQuantity += quantity * instance.AppliedPackaging.Quantity;
                                MelonLogger.Msg($"[MixQuest] Still including mismatched packaging: added {quantity} {instance.AppliedPackaging.Name}(s) with {quantity * instance.AppliedPackaging.Quantity} units");
                            }
                        }
                        else
                        {
                            // Unpackaged product
                            typeQuantity += quantity;
                            MelonLogger.Msg($"[MixQuest] Added {quantity} unpackaged units, total now: {typeQuantity}");
                        }
                    }

                    MelonLogger.Msg($"[MixQuest] Product type {type.Name}: Total {typeQuantity} units, Packaging: {typePackagingType ?? "None"}, Packaged Count: {typePackagedQuantity}");

                    // Check if we can improve this product - use ProductValidator directly
                    MelonLogger.Msg($"[MixQuest] DEBUG: Calling ProductValidator.FindImprovedProduct for {productDef.Name} (ID: {productDef.ID})");

                    // Simplify - just use the product validator directly, no special handling
                    var improvedProduct = ProductValidator.FindImprovedProduct(productDef.ID);

                    MelonLogger.Msg($"[MixQuest] FindImprovedProduct for {productDef.Name} returned: {(improvedProduct != null ? improvedProduct.Name : "NULL")}");

                    // Check if the product is the same or null, meaning it can't be improved
                    if (improvedProduct == productDef)
                    {
                        // The product is already high quality - log this and inform the user
                        MelonLogger.Msg($"[MixQuest] Product {productDef.Name} is already highest quality of type {type.Name}, can't improve it");

                        if (_mixer != null)
                        {
                            // Single clear message with instructions
                            _mixer.SendTextMessage($"Sorry boss, {productDef.Name} is already the highest quality {type.Name.Replace("Definition", "")} available. Your product is still in the dead drop. Let me know when you want to try again with a different product.");

                            // Keep the products in the drop and cancel the quest
                            FailQuest("Product already highest quality", false);

                            // Reset quest active flag and mixer state to allow starting a new quest
                            QuestActive = false;
                            _mixer.ResetQuestState();
                            _mixer.OfferNewQuest();

                            return;
                        }
                    }
                    else if (improvedProduct == null)
                    {
                        // No improved product can be found - inform the user
                        MelonLogger.Msg($"[MixQuest] No improved variant for {productDef.Name} (type: {type.Name}) can be found");

                        if (_mixer != null)
                        {
                            // Single clear message with instructions
                            _mixer.SendTextMessage($"Sorry boss, I can't find a better version of {productDef.Name} to make for you. Your product is still in the dead drop. Let me know when you want to try with something else.");

                            // Keep the products in the drop and cancel the quest
                            FailQuest("No improved product variant found", false);

                            // Reset quest active flag and mixer state to allow starting a new quest
                            QuestActive = false;
                            _mixer.ResetQuestState();
                            _mixer.OfferNewQuest();

                            return;
                        }
                    }
                    else
                    {
                        // We found a valid improved product! Proceed with the quest
                        MelonLogger.Msg($"[MixQuest] DEBUG: Found valid improved product {improvedProduct.Name} for {productDef.Name}");
                        try
                        {
                            // Create product data for processing
                            MelonLogger.Msg($"[MixQuest] DEBUG: Creating ProductData object with ID:{productDef.ID}, Name:{productDef.Name}, Quantity:{typeQuantity}");
                            var productData = new ProductData(productDef.ID, productDef.Name, typeQuantity);
                            productData.PackagingType = typePackagingType;
                            productData.PackagedQuantity = typePackagedQuantity;
                            productData.ProductPerPackage = typeProductPerPackage;
                            productData.ImprovedProduct = improvedProduct;

                            MelonLogger.Msg($"[MixQuest] DEBUG: Successfully created ProductData object, ImprovedProduct: {productData.ImprovedProduct?.Name ?? "NULL"}");

                            MelonLogger.Msg($"[MixQuest] DEBUG: About to add product to _mixData.Products, current count: {_mixData.Products.Count}");
                            _mixData.Products.Add(productData);
                            MelonLogger.Msg($"[MixQuest] SUCCESS: Added {typeQuantity}x {productDef.Name} to be improved to {improvedProduct.Name}, new count: {_mixData.Products.Count}");
                        }
                        catch (Exception ex)
                        {
                            // Log any errors that might occur when adding the product
                            MelonLogger.Error($"[MixQuest] Error adding product to _mixData.Products: {ex.Message}, Stack trace: {ex.StackTrace}");

                            // Try to diagnose what went wrong
                            if (productDef == null)
                                MelonLogger.Error("[MixQuest] ERROR: productDef is null");
                            if (improvedProduct == null)
                                MelonLogger.Error("[MixQuest] ERROR: improvedProduct is null");
                            if (_mixData == null)
                                MelonLogger.Error("[MixQuest] ERROR: _mixData is null");
                            if (_mixData?.Products == null)
                                MelonLogger.Error("[MixQuest] ERROR: _mixData.Products is null");
                        }
                    }
                }
                else
                {
                    MelonLogger.Error($"[MixQuest] DEBUG: ProductDef is null for type {type.Name}");
                }
            }

            // Check for threading issues by verifying product list is still intact
            MelonLogger.Msg($"[MixQuest] DEBUG: After processing all products, count is {_mixData.Products.Count}");

            // Debug output of products list
            MelonLogger.Msg($"[MixQuest] Final product list contains {_mixData.Products.Count} product type(s):");
            foreach (var prod in _mixData.Products)
            {
                MelonLogger.Msg($"[MixQuest] - {prod.Quantity}x {prod.Name} (Packaging: {prod.PackagingType ?? "None"}) → {prod.ImprovedProduct?.Name ?? "NO IMPROVEMENT"}");
            }

            // If we couldn't process any of the products, fail the quest
            if (_mixData.Products.Count == 0)
            {
                MelonLogger.Msg($"[MixQuest] Products count is 0 after processing, canProcessAllProducts={canProcessAllProducts}");

                // Special handling for cases where we found valid products but failed to add them
                if (totalProductQuantity > 0 && canProcessAllProducts && productsByType.Count > 0)
                {
                    MelonLogger.Error("[MixQuest] Critical error: Valid products found but none added to _mixData.Products!");

                    // Try to extract info about the first product for a fallback solution
                    var firstProductType = productsByType.FirstOrDefault();
                    if (firstProductType.Value != null && firstProductType.Value.Count > 0)
                    {
                        var instance = firstProductType.Value[0].Instance;
                        var quantity = firstProductType.Value[0].Quantity;

                        if (instance != null && instance.Definition is ProductDefinition productDef)
                        {
                            // Attempt to find the improved product one more time
                            MelonLogger.Msg($"[MixQuest] DEBUG: Trying fallback approach with {productDef.Name}");
                            var improvedProduct = ProductValidator.FindImprovedProduct(productDef);

                            if (improvedProduct != null && improvedProduct != productDef)
                            {
                                // Create a fallback product entry to allow the quest to continue
                                var packagedQty = instance.IsPackaged ? quantity : 0;
                                var productQty = instance.IsPackaged ? quantity * instance.AppliedPackaging.Quantity : quantity;
                                var pkgType = instance.IsPackaged ? instance.AppliedPackaging.Name : null;
                                var pkgQty = instance.IsPackaged ? instance.AppliedPackaging.Quantity : 0;

                                MelonLogger.Msg($"[MixQuest] DEBUG: Creating fallback ProductData for {productDef.Name} → {improvedProduct.Name}");

                                // Use a slightly different approach for creating the product data
                                var fallbackProduct = new ProductData(productDef.ID, productDef.Name, productQty);
                                fallbackProduct.PackagingType = pkgType;
                                fallbackProduct.PackagedQuantity = packagedQty;
                                fallbackProduct.ProductPerPackage = pkgQty;
                                fallbackProduct.ImprovedProduct = improvedProduct;

                                // Add the product using a direct list access approach
                                if (_mixData.Products == null)
                                {
                                    MelonLogger.Error("[MixQuest] ERROR: _mixData.Products is null during fallback");
                                    _mixData.Products = new List<ProductData>();
                                }

                                // Double check if MixData is properly initialized
                                if (_mixData == null)
                                {
                                    MelonLogger.Error("[MixQuest] ERROR: _mixData is null during fallback, creating new instance");
                                    _mixData = new MixQuestData();
                                }

                                _mixData.Products.Add(fallbackProduct);
                                MelonLogger.Msg($"[MixQuest] Added fallback product: {productQty}x {productDef.Name} to be improved to {improvedProduct.Name}, new count: {_mixData.Products.Count}");

                                // Continue with the quest - skip the failure code below
                                goto ProcessProductsNormally;
                            }
                            else
                            {
                                MelonLogger.Error($"[MixQuest] DEBUG: Fallback failed - improvedProduct is {(improvedProduct == null ? "NULL" : "same as input")}");
                            }
                        }
                        else
                        {
                            MelonLogger.Error("[MixQuest] DEBUG: Fallback failed - instance or Definition is null");
                        }
                    }
                    else
                    {
                        MelonLogger.Error("[MixQuest] DEBUG: Fallback failed - firstProductType.Value is null or empty");
                    }
                }

                if (canProcessAllProducts) // This means there were products but none could be improved
                {
                    MelonLogger.Msg("[MixQuest] No products could be improved, failing quest");
                    if (_mixer != null)
                    {
                        _mixer.SendTextMessage("Sorry boss, none of these products can be improved. Try bringing me something of lower quality that I can work with.");

                        // Reset quest active flag to allow starting a new quest
                        QuestActive = false;
                        _mixer.ResetQuestState();
                        _mixer.OfferNewQuest();
                    }
                    FailQuest("No products could be improved", false);
                    return;
                }
            }
            else
            {
                MelonLogger.Msg("[MixQuest] Successfully found products to improve, proceeding with quest");
            }

        ProcessProductsNormally:
            // For backward compatibility, set the legacy fields based on the first product
            if (_mixData.Products.Count > 0)
            {
                var firstProduct = _mixData.Products[0];
                _mixData.ProductId = firstProduct.Id;
                _mixData.ProductName = _mixData.HasMultipleProducts ?
                    _mixData.GetProductNamesList() :
                    firstProduct.Name;
                _mixData.Quantity = _mixData.TotalQuantity;
                _mixData.PackagingType = firstProduct.PackagingType;
                _mixData.PackagedQuantity = firstProduct.PackagedQuantity;
                _mixData.ProductPerPackage = firstProduct.ProductPerPackage;

                // IMPORTANT: Mark input as delivered to proceed with the quest
                _mixData.InputDelivered = true;

                // Remove the products from the drop
                RemoveProductsFromDrop();

                // Fire event that products have been delivered
                OnProductDelivered?.Invoke(deliveredProducts);

                // Calculate the cost for this mix
                if (_mixer != null)
                {
                    // Increase cost by 20% per additional product type when mixing multiple types
                    float multiTypeCostFactor = 1f + ((_mixData.Products.Count - 1) * 0.2f);

                    // Calculate base cost using the total product quantity and first product type (for backward compatibility)
                    int baseCost = _mixer.CalculateMixingCost(_mixData.ProductId, _mixData.TotalQuantity);

                    // Apply multi-type factor if mixing multiple product types
                    _mixData.Cost = _mixData.HasMultipleProducts ?
                        (int)(baseCost * multiTypeCostFactor) :
                        baseCost;

                    MelonLogger.Msg($"[MixQuest] Calculated mixing cost: ${_mixData.Cost}" +
                        (_mixData.HasMultipleProducts ? $" (includes multi-type factor: {multiTypeCostFactor}x)" : ""));
                }

                // Transition to payment phase
                TransitionToPaymentPhase();
            }
            else
            {
                MelonLogger.Error("[MixQuest] Critical error: Products list is empty after processing");
                FailQuest("No products could be improved", false);
            }
        }

        // Remove the products from the drop after delivery
        private void RemoveProductsFromDrop()
        {
            MelonLogger.Msg($"[MixQuest] Removing products from dead drop");

            if (_mixData.DeliveryDeadDrop?.Storage == null)
            {
                MelonLogger.Error("[MixQuest] DeliveryDeadDrop or Storage is null when trying to remove products!");
                return;
            }

            // If using new multi-product system
            if (_mixData.Products.Count > 0)
            {
                // Create a dictionary to track which product IDs to remove
                var productsToRemove = new Dictionary<string, ProductData>();
                foreach (var product in _mixData.Products)
                {
                    productsToRemove[product.Id] = product;
                }

                MelonLogger.Msg($"[MixQuest] Removing {_mixData.Products.Count} different product types");

                // Track how many we've removed of each type
                var removedCounts = new Dictionary<string, int>(); // Product ID -> removed count
                var removedPackages = new Dictionary<string, int>(); // Product ID -> removed package count

                // Process all slots in the storage
                foreach (var slot in _mixData.DeliveryDeadDrop.Storage.Slots)
                {
                    if (slot.ItemInstance is ProductInstance product)
                    {
                        string productId = product.Definition.ID;

                        // Check if this is a product we need to remove
                        if (productsToRemove.ContainsKey(productId))
                        {
                            var productData = productsToRemove[productId];

                            if (!string.IsNullOrEmpty(productData.PackagingType) && product.IsPackaged &&
                                product.AppliedPackaging.Name == productData.PackagingType)
                            {
                                // Handle packaged product
                                int packagesInSlot = slot.Quantity;

                                // Get the count of packages we've already removed for this product
                                int alreadyRemovedPackages = 0;
                                removedPackages.TryGetValue(productId, out alreadyRemovedPackages);

                                int packagesToRemove = Math.Min(packagesInSlot, productData.PackagedQuantity - alreadyRemovedPackages);

                                if (packagesToRemove > 0)
                                {
                                    // Calculate product quantity being removed
                                    int productsRemoved = packagesToRemove * product.AppliedPackaging.Quantity;

                                    // Remove the packages from the slot
                                    slot.AddQuantity(-packagesToRemove);

                                    // Update trackers
                                    removedPackages[productId] = alreadyRemovedPackages + packagesToRemove;

                                    // Update the product count
                                    int alreadyRemovedProducts = 0;
                                    removedCounts.TryGetValue(productId, out alreadyRemovedProducts);
                                    removedCounts[productId] = alreadyRemovedProducts + productsRemoved;

                                    MelonLogger.Msg($"[MixQuest] Removed {packagesToRemove}x {productData.PackagingType} containing {productsRemoved} units of {product.Definition.Name} from slot");
                                }
                            }
                            else if (string.IsNullOrEmpty(productData.PackagingType) && !product.IsPackaged)
                            {
                                // Handle unpackaged product
                                int productsInSlot = slot.Quantity;

                                // Get the count of products we've already removed
                                int alreadyRemoved = 0;
                                removedCounts.TryGetValue(productId, out alreadyRemoved);

                                int productUnitsToRemove = Math.Min(productsInSlot, productData.Quantity - alreadyRemoved);

                                if (productUnitsToRemove > 0)
                                {
                                    // Remove the products from the slot
                                    slot.AddQuantity(-productUnitsToRemove);

                                    // Update tracker
                                    removedCounts[productId] = alreadyRemoved + productUnitsToRemove;

                                    MelonLogger.Msg($"[MixQuest] Removed {productUnitsToRemove} unpackaged units of {product.Definition.Name} from slot");
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                // Legacy code for single product type (backward compatibility)
                // Get required amount and product ID
                int requiredQuantity = _mixData.Quantity;
                string requiredProductId = _mixData.ProductId;
                string packagingType = _mixData.PackagingType;

                // Make sure we have a product ID
                if (string.IsNullOrEmpty(requiredProductId))
                {
                    MelonLogger.Error("[MixQuest] Cannot remove products - ProductId is null or empty");
                    return;
                }

                MelonLogger.Msg($"[MixQuest] Removing {requiredQuantity}x {requiredProductId} (Packaging: {packagingType ?? "None"})");

                // Track how many we've removed
                int removedQuantity = 0;
                int removedPackages = 0;

                // Process all slots in the storage
                foreach (var slot in _mixData.DeliveryDeadDrop.Storage.Slots)
                {
                    if (slot.ItemInstance is ProductInstance product &&
                        product.Definition.ID == requiredProductId)
                    {
                        if (!string.IsNullOrEmpty(packagingType) && product.IsPackaged &&
                            product.AppliedPackaging.Name == packagingType)
                        {
                            // Handle packaged product
                            int packagesInSlot = slot.Quantity;
                            int packagesToRemove = Math.Min(packagesInSlot, _mixData.PackagedQuantity - removedPackages);

                            if (packagesToRemove > 0)
                            {
                                // Calculate product quantity being removed
                                int productsRemoved = packagesToRemove * product.AppliedPackaging.Quantity;

                                // Remove the packages from the slot
                                slot.AddQuantity(-packagesToRemove);

                                // Update trackers
                                removedPackages += packagesToRemove;
                                removedQuantity += productsRemoved;

                                MelonLogger.Msg($"[MixQuest] Removed {packagesToRemove}x {packagingType} containing {productsRemoved} units from slot");

                                // Stop if we've removed all needed packages
                                if (removedPackages >= _mixData.PackagedQuantity)
                                    break;
                            }
                        }
                        else if (string.IsNullOrEmpty(packagingType) && !product.IsPackaged)
                        {
                            // Handle unpackaged product
                            int productsInSlot = slot.Quantity;
                            int productsToRemove = Math.Min(productsInSlot, requiredQuantity - removedQuantity);

                            if (productsToRemove > 0)
                            {
                                // Remove the products from the slot
                                slot.AddQuantity(-productsToRemove);

                                // Update tracker
                                removedQuantity += productsToRemove;

                                MelonLogger.Msg($"[MixQuest] Removed {productsToRemove} unpackaged units from slot");

                                // Stop if we've removed all needed products
                                if (removedQuantity >= requiredQuantity)
                                    break;
                            }
                        }
                    }
                }

                // Log how many products were removed
                if (removedQuantity >= requiredQuantity)
                {
                    MelonLogger.Msg($"[MixQuest] Successfully removed all {requiredQuantity} units of product");
                }
                else
                {
                    MelonLogger.Warning($"[MixQuest] Only removed {removedQuantity}/{requiredQuantity} units of product");
                }
            }
        }

        // Transition to the payment phase
        private void TransitionToPaymentPhase()
        {
            MelonLogger.Msg($"[MixQuest] Transitioning to payment phase");

            // Create fee entry 
            string paymentText = _mixData.HasMultipleProducts ?
                $"Pay The Mixer ${_mixData.Cost} to refine your {_mixData.GetProductNamesList()}" :
                $"Pay The Mixer ${_mixData.Cost} to refine your {_mixData.ProductName}";

            _paymentEntry = AddEntry(paymentText);
            _paymentEntry.Begin();

            // Update the quest state
            _mixData.State = MixQuestState.AwaitingPayment;
            _mixData.FeeRequested = true;

            // Send notifications
            if (_mixer != null)
            {
                // Fire event for fee requested
                OnFeeRequested?.Invoke(this, _mixData.Cost);
            }

            if (_deliveryEntry != null)
            {
                _deliveryEntry.Complete();
                MelonLogger.Msg($"[MixQuest] Completed delivery entry");
            }
        }

        // Transition to the processing phase
        private void TransitionToProcessingPhase()
        {
            MelonLogger.Msg($"[MixQuest] Transitioning to processing phase");

            // Determine days required
            _startDay = (int)TimeManager.CurrentDay;

            // 1 day per 500 raw product
            int totalQuantity = _mixData.TotalQuantity;
            _requiredDays = (int)Math.Ceiling(totalQuantity / 500.0f);

            // Add time for multiple product types
            if (_mixData.HasMultipleProducts)
            {
                _requiredDays += _mixData.Products.Count - 1; // Add 1 day per additional product type
                MelonLogger.Msg($"[MixQuest] Added {_mixData.Products.Count - 1} days for processing multiple product types");
            }

            MelonLogger.Msg($"[MixQuest] Processing will take {_requiredDays} days, starting from day {_startDay}");

            // Set finish time
            DateTime now = GetCurrentDateTime();
            _mixData.StartTime = now;
            _mixData.FinishTime = now.AddDays(_requiredDays);

            // Create a new quest entry for waiting
            string waitingText = _mixData.HasMultipleProducts ?
                $"Wait for The Mixer to refine your {_mixData.GetProductNamesList()} (ready in {_requiredDays} day{(_requiredDays > 1 ? "s" : "")})" :
                $"Wait for The Mixer to refine your {_mixData.ProductName} (ready in {_requiredDays} day{(_requiredDays > 1 ? "s" : "")})";

            // Check if waiting entry already exists (in case of reloading), and use it if it does
            if (_waitingEntry == null)
            {
                _waitingEntry = AddEntry(waitingText);
                MelonLogger.Msg($"[MixQuest] Created new waiting entry: {waitingText}");
            }
            else
            {
                // Update existing waiting entry
                _waitingEntry.Title = waitingText;
                MelonLogger.Msg($"[MixQuest] Updated existing waiting entry: {waitingText}");
            }

            // Explicitly begin the waiting entry to ensure it's active
            _waitingEntry.Begin();
            MelonLogger.Msg($"[MixQuest] Started waiting entry");

            // Update state
            _mixData.State = MixQuestState.Processing;
            _mixData.ProcessStarted = true;
            _mixData.FeePaid = true;

            // Send notification
            if (_mixer != null)
            {
                string processingMessage = _mixData.HasMultipleProducts ?
                    $"Got your payment, boss. I'll start working on your {_mixData.GetProductNamesList()} right away. Should be ready in about {_requiredDays} day{(_requiredDays > 1 ? "s" : "")}. I'll message you when it's done." :
                    $"Got your payment, boss. I'll start working on your {_mixData.ProductName} right away. Should be ready in about {_requiredDays} day{(_requiredDays > 1 ? "s" : "")}. I'll message you when it's done.";

                _mixer.SendTextMessage(processingMessage);

                // Fire the on process started event
                OnProcessStarted?.Invoke(this);
            }

            if (_paymentEntry != null)
            {
                _paymentEntry.Complete();
                MelonLogger.Msg($"[MixQuest] Completed payment entry");
            }
        }

        // Check for cash payment in the dead drop
        private void CheckForPayment()
        {
            if (_mixData.DeliveryDeadDrop == null) return;

            MelonLogger.Msg("[MixQuest] Checking for payment in dead drop");

            // Look for cash items in the storage
            int totalCash = 0;
            List<ItemSlotInstance> cashSlots = new List<ItemSlotInstance>();

            foreach (var slot in _mixData.DeliveryDeadDrop.Storage.Slots)
            {
                if (slot.ItemInstance != null)
                {
                    // Check if it's a cash item by category
                    if (slot.ItemInstance.Definition.Category == ItemCategory.Cash)
                    {
                        // For cash items, we need to get the actual cash value using reflection to access Balance
                        if (slot.ItemInstance is CashInstance cashInstance)
                        {
                            // Use reflection to access the internal Balance property
                            float balance = 0;
                            try
                            {
                                // First try to get the S1CashInstance field which is the wrapped game object
                                var cashInstanceType = cashInstance.GetType();
                                var s1CashInstanceProperty = cashInstanceType.GetProperty("S1CashInstance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                                if (s1CashInstanceProperty != null)
                                {
                                    var s1CashInstance = s1CashInstanceProperty.GetValue(cashInstance);
                                    if (s1CashInstance != null)
                                    {
                                        // Now get the Balance property from the S1CashInstance
                                        var balanceProperty = s1CashInstance.GetType().GetProperty("Balance");
                                        if (balanceProperty != null)
                                        {
                                            var balanceValue = balanceProperty.GetValue(s1CashInstance);
                                            if (balanceValue != null && float.TryParse(balanceValue.ToString(), out float floatBalance))
                                            {
                                                balance = floatBalance;
                                                MelonLogger.Msg($"[MixQuest] Found cash with balance: ${balance}");
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                MelonLogger.Error($"[MixQuest] Error accessing cash balance via reflection: {ex.Message}");
                            }

                            totalCash += (int)balance;
                            cashSlots.Add(slot);
                            MelonLogger.Msg($"[MixQuest] Found cash: ${balance}, total: ${totalCash}");
                        }
                        else
                        {
                            // Fallback for non-CashInstance cash items
                            int estimatedValue = slot.Quantity * 1000; // Assume $1000 per cash item
                            totalCash += estimatedValue;
                            cashSlots.Add(slot);
                            MelonLogger.Msg($"[MixQuest] Found non-CashInstance cash item, estimated value: ${estimatedValue}, total: ${totalCash}");
                        }
                    }
                }
            }

            MelonLogger.Msg($"[MixQuest] Total cash found: ${totalCash}, required: ${_mixData.Cost}");

            // Always accept any amount of cash as a partial payment
            if (totalCash > 0)
            {
                MelonLogger.Msg("[MixQuest] Accepting partial payment");

                // Calculate how much cash to take and how much is still needed
                int amountToTake = Math.Min(totalCash, _mixData.Cost);
                int remainingCost = _mixData.Cost - amountToTake;

                // Take the available cash
                int remainingToRemove = amountToTake;

                foreach (var slot in cashSlots)
                {
                    if (remainingToRemove <= 0)
                        break;

                    if (slot.ItemInstance is CashInstance cashInstance)
                    {
                        // Get the current balance via reflection
                        float currentBalance = 0;
                        bool gotBalance = false;

                        try
                        {
                            // First try to get the S1CashInstance field which is the wrapped game object
                            var cashInstanceType = cashInstance.GetType();
                            var s1CashInstanceProperty = cashInstanceType.GetProperty("S1CashInstance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                            if (s1CashInstanceProperty != null)
                            {
                                var s1CashInstance = s1CashInstanceProperty.GetValue(cashInstance);
                                if (s1CashInstance != null)
                                {
                                    // Now get the Balance property from the S1CashInstance
                                    var balanceProperty = s1CashInstance.GetType().GetProperty("Balance");
                                    if (balanceProperty != null)
                                    {
                                        var balanceValue = balanceProperty.GetValue(s1CashInstance);
                                        if (balanceValue != null && float.TryParse(balanceValue.ToString(), out float floatBalance))
                                        {
                                            currentBalance = floatBalance;
                                            gotBalance = true;
                                            MelonLogger.Msg($"[MixQuest] Got cash balance via reflection: ${currentBalance}");
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            MelonLogger.Error($"[MixQuest] Error getting current balance via reflection: {ex.Message}");
                        }

                        // Calculate how much to remove from this cash instance
                        float amountToRemove = Math.Min(currentBalance, remainingToRemove);

                        // Adjust the balance by removing only what we need using the public API
                        cashInstance.AddQuantity(-amountToRemove);

                        // Update the remaining amount to remove
                        remainingToRemove -= (int)amountToRemove;

                        MelonLogger.Msg($"[MixQuest] Removed ${amountToRemove} from cash with balance ${currentBalance}, remaining to remove: ${remainingToRemove}");

                        // Check if balance is now zero - use slot.Quantity as a simple check
                        if (slot.Quantity <= 0)
                        {
                            MelonLogger.Msg("[MixQuest] Cash slot is now empty");
                        }
                    }
                    else
                    {
                        // Fallback approach for non-CashInstance items
                        int valuePerItem = 1000; // Assume $1000 per item
                        int itemsToRemove = Math.Min(slot.Quantity, (int)Math.Ceiling(remainingToRemove / (float)valuePerItem));
                        int valueRemoved = itemsToRemove * valuePerItem;

                        slot.AddQuantity(-itemsToRemove);
                        remainingToRemove -= valueRemoved;

                        MelonLogger.Msg($"[MixQuest] Removed {itemsToRemove} cash items at ${valuePerItem} each, remaining to remove: ${remainingToRemove}");
                    }
                }

                // Update the remaining cost in the quest data
                _mixData.Cost = remainingCost;

                // Check if the fee is fully paid
                if (remainingCost <= 0)
                {
                    MelonLogger.Msg("[MixQuest] Fee fully paid");

                    // Remove products (now handled inside TransitionToProcessingPhase)
                    RemoveProductsFromDrop();

                    // Start the processing phase - this will create the waiting entry
                    TransitionToProcessingPhase();

                    // Notify about payment
                    OnFeePaid?.Invoke(this);

                    // Complete payment phase
                    _mixData.FeePaid = true;
                    if (_paymentEntry != null)
                    {
                        _paymentEntry.Complete();
                        MelonLogger.Msg("[MixQuest] Completed payment entry");
                    }
                }
                else
                {
                    MelonLogger.Msg($"[MixQuest] Partial payment accepted, ${remainingCost} still needed");

                    // Update the payment entry to show the remaining amount needed
                    if (_paymentEntry != null)
                    {
                        string paymentText = _mixData.HasMultipleProducts ?
                            $"Pay The Mixer ${remainingCost} more to refine your {_mixData.GetProductNamesList()}" :
                            $"Pay The Mixer ${remainingCost} more to refine your {_mixData.ProductName}";

                        _paymentEntry.Title = paymentText;
                    }

                    // Send a message to the player if The Mixer reference exists
                    if (_mixer != null)
                    {
                        _mixer.SendTextMessage($"Thanks for the partial payment. I still need ${remainingCost} more to start working on your product.");
                    }
                }
            }
            else
            {
                MelonLogger.Msg("[MixQuest] No payment found, waiting for payment");
            }
        }

        // Called by The Mixer when processing is complete
        public void CompleteProcessing()
        {
            // Don't use try-catch here - let errors propagate up properly
            if (_mixData.State != MixQuestState.Processing)
            {
                MelonLogger.Warning($"[MixQuest] CompleteProcessing called but state is {_mixData.State}, not Processing");
                return;
            }

            _mixData.State = MixQuestState.ReadyForPickup;
            _mixData.ProcessCompleted = true;
            _mixData.PickupNotificationSent = true;

            // Setup a pickup dead drop (different from delivery)
            SetupPickupDeadDrop();

            // Make sure we have a product name for notifications
            if (string.IsNullOrEmpty(_mixData.ProductName))
            {
                if (_mixData.HasMultipleProducts)
                {
                    _mixData.ProductName = _mixData.GetProductNamesList();
                }
                else
                {
                    var productDef = ProductManager.DiscoveredProducts?.FirstOrDefault(p => p.ID == _mixData.ProductId);
                    if (productDef != null)
                    {
                        _mixData.ProductName = productDef.Name;
                    }
                    else
                    {
                        _mixData.ProductName = _mixData.ProductId;
                    }
                }
            }

            // Send notification about completion - this is the single place we notify about pickup
            if (_mixer != null)
            {
                string completionMessage;

                if (_mixData.HasMultipleProducts)
                {
                    completionMessage = $"Good news, boss! I've finished refining your {_mixData.GetProductNamesList()}. " +
                        $"They came out real nice - higher purity and potency. You can pick them up at the dead drop at the marked drop";
                }
                else
                {
                    completionMessage = $"Good news, boss! I've finished refining your {_mixData.ProductName}. " +
                        $"It came out real nice - higher purity and potency. You can pick it up at the dead drop at the marked drop";
                }

                _mixer.SendTextMessage(completionMessage);

                // Fire the on process completed event
                OnProcessCompleted?.Invoke(this);
            }

            // Create pick-up quest entry
            string pickupText = _mixData.HasMultipleProducts ?
                $"Pick up your refined {_mixData.GetProductNamesList()} from the dead drop" :
                $"Pick up your refined {_mixData.ProductName} from the dead drop";

            _pickupEntry = AddEntry(pickupText, _mixData.PickupDeadDrop?.Position);
            _pickupEntry.Begin();

            // Complete the waiting entry
            if (_waitingEntry != null)
            {
                _waitingEntry.Complete();
                MelonLogger.Msg("[MixQuest] Completed waiting entry");
            }

            MelonLogger.Msg("[MixQuest] Processing completed, pickup drop set up");
        }

        // Place the refined product in the pickup dead drop
        private void PlaceRefinedProduct()
        {
            if (_mixData.PickupDeadDrop?.Storage == null)
            {
                MelonLogger.Error("[MixQuest] Pickup dead drop or its storage is null, can't place product");
                return;
            }

            try
            {
                // Clear any existing items in the storage before placing new ones
                foreach (var slot in _mixData.PickupDeadDrop.Storage.Slots)
                {
                    if (slot.ItemInstance != null && slot.Quantity > 0)
                    {
                        slot.AddQuantity(-slot.Quantity);
                    }
                }

                // If using the new multi-product system
                if (_mixData.Products.Count > 0)
                {
                    MelonLogger.Msg($"[MixQuest] Placing {_mixData.Products.Count} different refined product types in pickup drop");

                    foreach (var productData in _mixData.Products)
                    {
                        PlaceRefinedProductOfType(productData);
                    }
                }
                else
                {
                    // Legacy code for single product
                    MelonLogger.Msg($"[MixQuest] Placing refined product in pickup drop: {_mixData.ProductId}, Quantity: {_mixData.Quantity}");

                    // Find the product definition
                    var productDef = ProductManager.DiscoveredProducts
                        .FirstOrDefault(p => p.ID == _mixData.ProductId);

                    if (productDef == null)
                    {
                        MelonLogger.Error($"[MixQuest] Failed to find product definition for {_mixData.ProductId}");
                        return;
                    }

                    // Now look for an improved variant of this product
                    var improvedProduct = ProductValidator.FindImprovedProduct(productDef);

                    // Check for the case where the product is already high quality
                    if (improvedProduct == productDef)
                    {
                        // The product is already high quality - notify the user and fail the quest
                        if (_mixer != null)
                        {
                            _mixer.SendTextMessage($"Sorry boss, {productDef.Name} is already high quality. I can only improve basic products. Your product is available for pickup at the dead drop.");
                        }

                        MelonLogger.Msg($"[MixQuest] Product {productDef.Name} is already high quality, will return original product");
                        // Continue with the original product - don't fail the quest
                    }
                    else if (improvedProduct != null)
                    {
                        MelonLogger.Msg($"[MixQuest] Will use improved product: {improvedProduct.Name} (ID: {improvedProduct.ID})");
                        productDef = improvedProduct;

                        // Since we found an improved product, check if we need to adjust the quantity based on value difference
                        float valueRatio = productDef.Price / (ProductManager.DiscoveredProducts.FirstOrDefault(p => p.ID == _mixData.ProductId)?.Price ?? 1);
                        if (valueRatio > 3)
                        {
                            // If the improved product is more than 3x valuable, reduce quantity to avoid giving too much value
                            int adjustedQuantity = Math.Max(1, (int)(_mixData.Quantity / (valueRatio / 2)));
                            MelonLogger.Msg($"[MixQuest] Adjusting quantity from {_mixData.Quantity} to {adjustedQuantity} due to high value ratio ({valueRatio:F2}x)");
                            _mixData.Quantity = adjustedQuantity;
                        }
                    }
                    else
                    {
                        MelonLogger.Msg($"[MixQuest] No improved product found for {productDef.Name}, using original");
                    }

                    CreateAndPlaceProduct(productDef, _mixData.Quantity);
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Error in PlaceRefinedProduct: {ex.Message}\n{ex.StackTrace}");
                throw; // Rethrow to be handled by the caller (SetupPickupDeadDrop)
            }
        }

        // Helper method to place a specific product type
        private void PlaceRefinedProductOfType(ProductData productData)
        {
            if (_mixData.PickupDeadDrop?.Storage == null)
            {
                MelonLogger.Error("[MixQuest] Storage is null in PlaceRefinedProductOfType");
                return;
            }

            MelonLogger.Msg($"[MixQuest] Placing refined product: {productData.Name}, Quantity: {productData.Quantity}");

            // Find the product definition if not already cached
            ProductDefinition productDef = null;

            if (productData.ImprovedProduct != null)
            {
                // Use the previously identified improved product from CheckForProducts
                productDef = productData.ImprovedProduct;
                MelonLogger.Msg($"[MixQuest] Using pre-determined improved product: {productDef.Name} (ID: {productDef.ID})");
            }
            else
            {
                // Find the original product definition
                productDef = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p.ID == productData.Id);

                if (productDef == null)
                {
                    MelonLogger.Error($"[MixQuest] Failed to find product definition for {productData.Id}");
                    return;
                }

                // Look for an improved variant
                var improvedProduct = ProductValidator.FindImprovedProduct(productDef);
                if (improvedProduct != null && improvedProduct != productDef)
                {
                    productDef = improvedProduct;
                    MelonLogger.Msg($"[MixQuest] Using improved product: {productDef.Name} (ID: {productDef.ID})");

                    // Check if we need to adjust quantity based on value difference
                    float valueRatio = productDef.Price / (ProductManager.DiscoveredProducts.FirstOrDefault(p => p.ID == productData.Id)?.Price ?? 1);
                    if (valueRatio > 3)
                    {
                        // If the improved product is more than 3x valuable, reduce quantity to avoid giving too much value
                        int adjustedQuantity = Math.Max(1, (int)(productData.Quantity / (valueRatio / 2)));
                        MelonLogger.Msg($"[MixQuest] Adjusting quantity from {productData.Quantity} to {adjustedQuantity} due to high value ratio ({valueRatio:F2}x)");
                        productData.Quantity = adjustedQuantity;
                    }
                }
            }

            // Verify the product definition is valid
            if (productDef == null)
            {
                MelonLogger.Error("[MixQuest] Product definition is null after lookup");
                return;
            }

            // Get storage reference
            var storage = _mixData.PickupDeadDrop.Storage;
            int totalToPlace = productData.Quantity;
            int totalRemaining = totalToPlace;

            MelonLogger.Msg($"[MixQuest] DEBUG: Creating and placing {totalToPlace} units of {productDef.Name} (ID: {productDef.ID})");

            // Calculate how to distribute the items (use max 5 slots or fewer)
            int maxSlotsToUse = Math.Min(5, storage.Slots.Length);
            int[] distribution = CalculateDistribution(totalToPlace, maxSlotsToUse);
            
            MelonLogger.Msg($"[MixQuest] Will distribute {totalToPlace} units across {distribution.Length} slots: [{string.Join(", ", distribution)}]");
            
            int placed = 0;
            
            // Set a delay between slot placements to avoid race conditions
            int slotIndex = 0;
            foreach (int amount in distribution)
            {
                if (amount <= 0) continue;
                
                try
                {
                    // Get a free slot - IMPORTANT: We directly find a free slot instead of using AddItem
                    ItemSlotInstance slot = null;
                    
                    // Look for an empty slot
                    for (int i = 0; i < storage.Slots.Length; i++)
                    {
                        if (storage.Slots[i].ItemInstance == null)
                        {
                            slot = storage.Slots[i];
                            break;
                        }
                    }
                    
                    if (slot == null)
                    {
                        MelonLogger.Error($"[MixQuest] No free slots found for placement {slotIndex}");
                        break;
                    }
                    
                    // Create a product instance with the desired amount
                    var productInstance = productDef.CreateInstance(amount);
                    if (productInstance == null)
                    {
                        MelonLogger.Error($"[MixQuest] Failed to create product instance for slot {slotIndex}");
                        continue;
                    }
                    
                    // Set the slot's item directly
                    storage.AddItem(productInstance);
                    
                    placed += amount;
                    MelonLogger.Msg($"[MixQuest] Placed {amount} units in slot {slotIndex} directly, total placed: {placed}/{totalToPlace}");
                    
                    // Small pause between operations to avoid race conditions
                    System.Threading.Thread.Sleep(50);
                    
                    slotIndex++;
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[MixQuest] Error placing in slot {slotIndex}: {ex.Message}");
                }
            }
            
            // Force save the storage
            try
            {
                MelonLogger.Msg($"[MixQuest] Placed {placed} of {totalToPlace} units total");
                
                // Explicitly call Save() to force persistence
                var storageType = storage.GetType();
                var saveMethod = storageType.GetMethod("Save", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (saveMethod != null)
                {
                    saveMethod.Invoke(storage, null);
                    MelonLogger.Msg("[MixQuest] Explicitly called Save() on storage");
                }
                
                // Force contents changed notification
                var contentChangedMethod = storageType.GetMethod("ContentsChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (contentChangedMethod != null)
                {
                    contentChangedMethod.Invoke(storage, null);
                    MelonLogger.Msg("[MixQuest] Called ContentsChanged method");
                }
                
                // Explicitly verify items were placed
                int verifiedAmount = 0;
                foreach (var slot in storage.Slots)
                {
                    if (slot != null && slot.ItemInstance is ProductInstance prod && 
                        prod.Definition.ID == productDef.ID && slot.Quantity > 0)
                    {
                        verifiedAmount += slot.Quantity;
                        MelonLogger.Msg($"[MixQuest] Verified {slot.Quantity} units in slot after placement");
                    }
                }
                
                MelonLogger.Msg($"[MixQuest] Verified total: {verifiedAmount}/{totalToPlace} units");
                
                // If we couldn't place all items, log a warning
                if (verifiedAmount < totalToPlace)
                {
                    MelonLogger.Warning($"[MixQuest] Could only place {verifiedAmount} of {totalToPlace} units");
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Error finalizing storage: {ex.Message}");
            }
        }
        
        // Helper method to calculate how to distribute items across slots
        private int[] CalculateDistribution(int totalItems, int maxSlots)
        {
            // Determine how many slots we actually need (don't use more than necessary)
            int slotsNeeded = Math.Min(maxSlots, (int)Math.Ceiling(totalItems / 100.0));
            slotsNeeded = Math.Max(1, slotsNeeded); // Always use at least 1 slot
            
            int[] distribution = new int[slotsNeeded];
            
            // Calculate base amount per slot
            int baseAmount = totalItems / slotsNeeded;
            
            // Initialize all slots with the base amount
            for (int i = 0; i < slotsNeeded; i++)
            {
                distribution[i] = baseAmount;
            }
            
            // Distribute remainder evenly starting from first slot
            int remainder = totalItems % slotsNeeded;
            for (int i = 0; i < remainder; i++)
            {
                distribution[i]++;
            }
            
            return distribution;
        }

        // Helper method to create and place a product in storage
        private void CreateAndPlaceProduct(ProductDefinition productDef, int quantity)
        {
            if (_mixData.PickupDeadDrop?.Storage == null || productDef == null)
            {
                MelonLogger.Error("[MixQuest] Storage or product definition is null in CreateAndPlaceProduct");
                return;
            }

            try
            {
                MelonLogger.Msg($"[MixQuest] Creating and placing {quantity} units of {productDef.Name} (ID: {productDef.ID})");

                // Place the product in up to 5 slots, distributing the total quantity as evenly as possible
                var storage = _mixData.PickupDeadDrop.Storage;
                int totalSlots = Math.Min(5, storage.Slots.Length);
                int baseStack = quantity / totalSlots;
                int remainder = quantity % totalSlots;

                // Make sure we're adding at least 1 item per slot
                baseStack = Math.Max(1, baseStack);

                // Track successful placements
                bool anyProductsAdded = false;

                for (int i = 0; i < totalSlots; i++)
                {
                    try
                    {
                        int stackQuantity = baseStack + (i < remainder ? 1 : 0);
                        if (stackQuantity <= 0) continue;

                        // Create the product instance
                        var productInstance = productDef.CreateInstance(stackQuantity);
                        if (productInstance == null)
                        {
                            MelonLogger.Error($"[MixQuest] Failed to create product instance for slot {i}");
                            continue;
                        }

                        // Try both methods to add the item

                        // Method 1: Use the AddItem API
                        storage.AddItem(productInstance);
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Error($"[MixQuest] Error adding product to slot {i}: {ex.Message}");
                        if (ex.InnerException != null)
                        {
                            MelonLogger.Error($"[MixQuest] Inner exception: {ex.InnerException.Message}");
                        }
                    }
                }



                // Force save the storage
                try
                {
                    var storageType = storage.GetType();
                    var saveMethod = storageType.GetMethod("Save", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (saveMethod != null)
                    {
                        saveMethod.Invoke(storage, null);
                        MelonLogger.Msg("[MixQuest] Explicitly called Save() on storage after product placement");
                    }

                    // Also try to trigger OnItemsChanged event if it exists
                    var onItemsChangedField = storageType.GetField("OnItemsChanged", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (onItemsChangedField != null)
                    {
                        var eventDelegate = onItemsChangedField.GetValue(storage) as Delegate;
                        if (eventDelegate != null)
                        {
                            eventDelegate.DynamicInvoke();
                            MelonLogger.Msg("[MixQuest] Triggered OnItemsChanged event");
                        }
                    }
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[MixQuest] Error trying to force storage update: {ex.Message}");
                }

                MelonLogger.Msg($"[MixQuest] Completed creating and placing products");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Error in CreateAndPlaceProduct: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // Helper method to find an improved variant of a product
        private ProductDefinition FindImprovedProduct(ProductDefinition baseDef)
        {
            if (baseDef == null) return null;

            MelonLogger.Msg($"[MixQuest] Looking for improved variant of {baseDef.Name} (ID: {baseDef.ID}) with price ${baseDef.Price}");

            try
            {
                // Use ProductValidator's improved product detection method
                return ProductValidator.FindImprovedProduct(baseDef.ID);
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Error finding improved product: {ex.Message}");
                if (ex.InnerException != null)
                {
                    MelonLogger.Error($"[MixQuest] Inner exception: {ex.InnerException.Message}");
                }
                MelonLogger.Error($"[MixQuest] Stack trace: {ex.StackTrace}");
                return null;
            }
        }

        // Helper method to calculate text similarity
        private int GetLevenshteinDistance(string a, string b)
        {
            if (string.IsNullOrEmpty(a))
                return string.IsNullOrEmpty(b) ? 0 : b.Length;

            if (string.IsNullOrEmpty(b))
                return a.Length;

            int lengthA = a.Length;
            int lengthB = b.Length;
            var distances = new int[lengthA + 1, lengthB + 1];

            // Initialize the distance array
            for (int i = 0; i <= lengthA; distances[i, 0] = i++) { }
            for (int j = 0; j <= lengthB; distances[0, j] = j++) { }

            for (int i = 1; i <= lengthA; i++)
            {
                for (int j = 1; j <= lengthB; j++)
                {
                    int cost = (b[j - 1] == a[i - 1]) ? 0 : 1;
                    distances[i, j] = Math.Min(
                        Math.Min(distances[i - 1, j] + 1, distances[i, j - 1] + 1),
                        distances[i - 1, j - 1] + cost);
                }
            }

            return distances[lengthA, lengthB];
        }

        // Setup the pickup dead drop
        private void SetupPickupDeadDrop()
        {
            try
            {
                // Choose a different dead drop than the delivery one
                _mixData.PickupDeadDrop = DeadDropManager.All
                    .Where(d => d != _mixData.DeliveryDeadDrop)
                    .OrderBy(_ => UnityEngine.Random.value)
                    .FirstOrDefault();

                if (_mixData.PickupDeadDrop == null)
                {
                    // Fall back to the same drop if no other is available
                    _mixData.PickupDeadDrop = _mixData.DeliveryDeadDrop;

                    if (_mixData.PickupDeadDrop == null)
                    {
                        MelonLogger.Error("[MixQuest] No valid dead drops found in the scene");
                        return;
                    }
                }

                MelonLogger.Msg($"[MixQuest] Selected pickup dead drop at {_mixData.PickupDeadDrop.Position}");

                // Verify the storage is valid before proceeding
                if (_mixData.PickupDeadDrop.Storage == null)
                {
                    MelonLogger.Error("[MixQuest] Dead drop storage is null");
                    return;
                }

                // Clear any existing items in the storage first
                try
                {
                    var storage = _mixData.PickupDeadDrop.Storage;
                    MelonLogger.Msg($"[MixQuest] Clearing pickup dead drop storage with {storage.Slots.Length} slots");

                    // Close the storage if it's open
                    storage.OnClosed += CheckPickupDeadDrop;
                    MelonLogger.Msg($"[MixQuest] Attached CheckPickupDeadDrop to drop at {_mixData.PickupDeadDrop.Position}");

                    // Place the refined product in the pickup drop
                    MelonLogger.Msg("[MixQuest] Placing products in pickup drop...");

                    // Ensure storage is empty now
                    bool allEmpty = true;
                    foreach (var slot in storage.Slots)
                    {
                        if (slot != null && slot.ItemInstance != null)
                        {
                            allEmpty = false;
                            break;
                        }
                    }

                    if (!allEmpty)
                    {
                        MelonLogger.Warning("[MixQuest] Storage not completely emptied, some slots still have items");
                    }
                    else
                    {
                        MelonLogger.Msg("[MixQuest] Storage successfully cleared");
                    }

                    // Now place the product after clearing
                    PlaceRefinedProduct();

                    // Verify products were placed
                    VerifyProductsPlaced();
                }
                catch (Exception ex)
                {
                    // Catch any exceptions in product placement to prevent freezes
                    MelonLogger.Error($"[MixQuest] Error in pickup drop setup: {ex.Message}\n{ex.StackTrace}");

                    try
                    {
                        // Attempt to place a test item - use something simple like a cuke or cash
                        var cukeDef = ItemManager.GetItemDefinition("cuke");
                        if (cukeDef != null)
                        {
                            var cukeInstance = cukeDef.CreateInstance(5);
                            if (cukeInstance != null)
                            {
                                _mixData.PickupDeadDrop.Storage.AddItem(cukeInstance);
                                MelonLogger.Msg("[MixQuest] Added cuke as a test item");
                            }
                        }
                    }
                    catch (Exception testEx)
                    {
                        MelonLogger.Error($"[MixQuest] Test item placement failed: {testEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Catch any exceptions that might cause freezes
                MelonLogger.Error($"[MixQuest] Error in SetupPickupDeadDrop: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // New helper method to verify products were successfully placed
        private void VerifyProductsPlaced()
        {
            if (_mixData.PickupDeadDrop?.Storage == null)
                return;

            var storage = _mixData.PickupDeadDrop.Storage;
            int productsFound = 0;

            MelonLogger.Msg("[MixQuest] Verifying product placement in dead drop");

            foreach (var slot in storage.Slots)
            {
                if (slot != null && slot.ItemInstance != null && slot.Quantity > 0)
                {
                    productsFound += slot.Quantity;
                    string itemType = "Unknown";

                    try
                    {
                        // Try to get more detailed item info
                        if (slot.ItemInstance is ProductInstance prodInstance)
                        {
                            itemType = $"Product: {prodInstance.Definition?.Name} (ID: {prodInstance.Definition?.ID})";
                        }
                        else
                        {
                            itemType = slot.ItemInstance.Definition?.Name ?? "Unknown";
                        }
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Error($"[MixQuest] Error getting item type: {ex.Message}");
                    }

                    MelonLogger.Msg($"[MixQuest] Verified item in slot: {itemType}, quantity: {slot.Quantity}");
                }
            }

            if (productsFound == 0)
            {
                MelonLogger.Error("[MixQuest] CRITICAL: No products found after placement attempt!");

                // Emergency fallback - try every single item approach we can think of
                try
                {
                    // Try to create and place a cuke item as an emergency fallback
                    var cukeDef = ItemManager.GetItemDefinition("cuke");
                    if (cukeDef != null)
                    {
                        var cukeInstance = cukeDef.CreateInstance(1);
                        if (cukeInstance != null)
                        {
                            storage.AddItem(cukeInstance);
                            MelonLogger.Msg("[MixQuest] EMERGENCY FALLBACK: Added cuke item to dead drop");
                        }
                    }
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[MixQuest] Emergency fallback failed: {ex.Message}");
                }
            }
            else
            {
                MelonLogger.Msg($"[MixQuest] Verification successful: {productsFound} product units found in dead drop");
            }
        }

        // Helper method to complete the pickup phase
        private void CompletePickupPhase()
        {
            // Don't use try-catch - handle errors specifically
            if (_mixData.State != MixQuestState.ReadyForPickup)
            {
                MelonLogger.Warning($"[MixQuest] CompletePickupPhase called but state is {_mixData.State}, not ReadyForPickup");
                return;
            }

            _mixData.State = MixQuestState.Completed;
            _mixData.ProductPickedUp = true;

            // Fire the on product picked up event
            OnProductPickedUp?.Invoke(this);

            // Complete the pickup entry
            if (_pickupEntry != null)
            {
                _pickupEntry.Complete();
                MelonLogger.Msg("[MixQuest] Completed pickup entry");
            }

            // Complete the quest
            CompleteQuest();
        }

        // Check if the player has picked up the product
        private void CheckPickupDeadDrop()
        {
            try
            {
                MelonLogger.Msg("[MixQuest] CheckPickupDeadDrop called - dead drop was closed");

                if (_mixData.State != MixQuestState.ReadyForPickup || _mixData.ProductPickedUp)
                {
                    MelonLogger.Msg($"[MixQuest] CheckPickupDeadDrop called but quest state is {_mixData.State} or product was already picked up");
                    return;
                }

                if (_mixData.PickupDeadDrop == null)
                {
                    MelonLogger.Error("[MixQuest] Pickup dead drop is null in CheckPickupDeadDrop");
                    CompletePickupPhase(); // Assume pickup completed if drop is null
                    return;
                }

                MelonLogger.Msg("[MixQuest] Checking if product was taken");

                // Assume product is taken until we find it in a slot
                bool productStillPresent = false;

                try
                {
                    var storage = _mixData.PickupDeadDrop.Storage;
                    if (storage == null)
                    {
                        MelonLogger.Error("[MixQuest] Storage is null when checking if product was taken");
                        // If the storage is null, it might mean the player has taken everything
                        CompletePickupPhase();
                        return;
                    }

                    // Log the total number of slots for debugging
                    MelonLogger.Msg($"[MixQuest] Storage has {storage.Slots.Length} slots to check");

                    // Count how many products are in the storage
                    int totalProductsCount = 0;

                    foreach (var slot in storage.Slots)
                    {
                        if (slot != null && slot.ItemInstance != null && slot.Quantity > 0)
                        {
                            // Log what product is still in the slot
                            string itemName = slot.ItemInstance.Definition?.Name ?? "unknown";
                            MelonLogger.Msg($"[MixQuest] Found item in slot: {itemName}, quantity: {slot.Quantity}");

                            if (slot.ItemInstance is ProductInstance)
                            {
                                totalProductsCount += slot.Quantity;
                                productStillPresent = true;
                            }
                        }
                    }

                    MelonLogger.Msg($"[MixQuest] Found a total of {totalProductsCount} product units in the storage");
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[MixQuest] Error checking storage slots: {ex.Message}\n{ex.StackTrace}");
                    // Assume the product was picked up if we get an error
                    productStillPresent = false;
                }

                // If no product found, complete the quest
                if (!productStillPresent)
                {
                    MelonLogger.Msg("[MixQuest] No products found in dead drop - completing pickup phase");
                    CompletePickupPhase();
                }
                else
                {
                    MelonLogger.Msg("[MixQuest] Products are still in the dead drop, not picked up yet");
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Exception in CheckPickupDeadDrop: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // Complete the entire quest
        private void CompleteQuest()
        {
            MelonLogger.Msg("[MixQuest] Quest completed successfully!");

            // Clean up before completing
            CleanupDeadDrops();

            // Unsubscribe from day change events
            TimeManager.OnDayPass -= CheckCompletionOnDayPass;
            TimeManager.OnDayPass -= CheckForPickupReminder;

            // Set the final state
            _mixData.State = MixQuestState.Completed;

            // Complete the quest in the base class
            Complete();

            // Fire the completion events so The Mixer NPC can handle it
            OnMixCompleted?.Invoke(this);
            OnQuestCompleted?.Invoke();

            // Reset static tracker so new quests can be created
            QuestActive = false;
        }

        // Fail the quest with a reason
        public void FailQuest(string reason, bool cleanupProducts = true)
        {
            MelonLogger.Warning($"[MixQuest] Failed: {reason}");

            // Clean up event handlers
            CleanupDeadDrops();

            // Cleanup products in the dead drop if requested
            if (cleanupProducts)
            {
                RemoveProductsFromDrop();
            }

            // Set state to failed
            _mixData.State = MixQuestState.Failed;

            // Call our local cleanup method
            OnFailed();

            // Fail the quest in S1API
            Fail();
            QuestActive = false;

            // Fire failed event
            OnMixFailed?.Invoke(this);

            if (_mixer != null)
            {
                try
                {
                    // Always reset quest state in the mixer to allow new quests
                    _mixer.ResetQuestState();
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[MixQuest] Failed to reset quest state: {ex.Message}");
                }
            }
        }

        protected override void OnCreated()
        {
            base.OnCreated();
            MelonLogger.Msg("[MixQuest] Quest OnCreated called");
        }

        // Clean up event handlers in both completion and failure cases
        private void OnCompleted()
        {
            // Clean up event handlers
            if (_mixData.DeliveryDeadDrop != null)
            {
                _mixData.DeliveryDeadDrop.Storage.OnClosed -= CheckDeadDropContents;
            }

            if (_mixData.PickupDeadDrop != null)
            {
                _mixData.PickupDeadDrop.Storage.OnClosed -= CheckPickupDeadDrop;
            }

            // Unsubscribe from TimeManager events
            TimeManager.OnDayPass -= CheckCompletionOnDayPass;
            TimeManager.OnDayPass -= CheckForPickupReminder;

            MelonLogger.Msg("[MixQuest] Clean up event handlers on quest completion");
        }

        private void OnFailed()
        {
            TimeManager.OnDayPass -= CheckCompletionOnDayPass;
            TimeManager.OnDayPass -= CheckForPickupReminder;

            // Make sure dead drop handlers are cleaned up
            CleanupDeadDrops();

            MelonLogger.Msg("[MixQuest] Failed event handlers cleaned up");
        }

        protected override void OnLoaded()
        {
            base.OnLoaded();
            MelonLogger.Msg("[MixQuest] Quest loaded from save");

            if (_mixData.State == MixQuestState.Processing)
            {
                // Recalculate days needed based on quantity
                if (_mixer != null)
                {
                    _requiredDays = _mixer.CalculateMixingDays(_mixData.ProductId, _mixData.Quantity);
                }
                else
                {
                    _requiredDays = (int)Math.Ceiling(_mixData.Quantity / 150.0f);
                }

                // Try to infer the start day from FinishTime
                if (_startDay < 0 && _mixData.FinishTime != default)
                {
                    TimeSpan timeFromNow = _mixData.FinishTime - DateTime.Now;
                    int daysRemaining = Math.Max(0, (int)Math.Ceiling(timeFromNow.TotalDays));
                    _startDay = (int)TimeManager.CurrentDay - (_requiredDays - daysRemaining);

                    MelonLogger.Msg($"[MixQuest] Inferred start day: {_startDay} (current day {(int)TimeManager.CurrentDay}, required days {_requiredDays}, days remaining {daysRemaining})");
                }

                // If we still don't have a start day, use current day and assume we just started
                if (_startDay < 0)
                {
                    _startDay = (int)TimeManager.CurrentDay;
                    MelonLogger.Msg($"[MixQuest] Using current day {_startDay} as start day");
                }

                // Recreate waiting entry if we're in processing phase and don't have one
                if (_waitingEntry == null && QuestEntries.Length >= 2)
                {
                    string dayText = _requiredDays == 1 ? "day" : "days";
                    _waitingEntry = QuestEntries[2]; // Assume it's the third entry (after delivery and payment)

                    if (_waitingEntry == null)
                    {
                        // Create a new waiting entry if it doesn't exist
                        _waitingEntry = AddEntry($"Wait {_requiredDays} {dayText} for the product to be mixed", Vector3.zero);
                        _waitingEntry.Begin();
                        MelonLogger.Msg("[MixQuest] Created new waiting entry on load");
                    }
                    else
                    {
                        MelonLogger.Msg("[MixQuest] Reconnected to existing waiting entry");
                    }
                }

                // Check if we should already be complete
                CheckCompletionOnDayPass();
            }

            // Continue with normal loading logic...
            // Find the delivery dead drop if it exists and reattach events
            if (_mixData.DeliveryDeadDrop != null)
            {
                _mixData.DeliveryDeadDrop.Storage.OnClosed += CheckDeadDropContents;
            }
            else if (QuestEntries.Length > 0)
            {
                // Try to find the dead drop by position
                Vector3 position = QuestEntries[0].POIPosition;
                var nearestDrop = DeadDropManager.All
                    .OrderBy(drop => Vector3.Distance(drop.Position, position))
                    .FirstOrDefault();

                if (nearestDrop != null)
                {
                    _mixData.DeliveryDeadDrop = nearestDrop;
                    _mixData.DeliveryDeadDrop.Storage.OnClosed += CheckDeadDropContents;
                    MelonLogger.Msg($"[MixQuest] Reconnected to delivery drop at {nearestDrop.Position}");
                }
            }

            // Find the pickup dead drop if we're in that phase
            if (_mixData.State == MixQuestState.ReadyForPickup && _mixData.PickupDeadDrop == null && QuestEntries.Length > 1)
            {
                Vector3 position = QuestEntries[QuestEntries.Length - 1].POIPosition;
                var nearestDrop = DeadDropManager.All
                    .OrderBy(drop => Vector3.Distance(drop.Position, position))
                    .FirstOrDefault();

                if (nearestDrop != null)
                {
                    _mixData.PickupDeadDrop = nearestDrop;
                    _mixData.PickupDeadDrop.Storage.OnClosed += CheckPickupDeadDrop;
                    MelonLogger.Msg($"[MixQuest] Reconnected to pickup drop at {nearestDrop.Position}");
                }
            }

            // Mark quest as active if it's not completed or failed
            if (_mixData.State != MixQuestState.Completed && _mixData.State != MixQuestState.Failed)
            {
                QuestActive = true;
            }
        }

        // Clean up all dead drop event handlers
        private void CleanupDeadDrops()
        {
            try
            {
                MelonLogger.Msg("[MixQuest] Beginning dead drop cleanup...");
                // Clear references to ensure garbage collection
                if (_mixData != null)
                {
                    _mixData.DeliveryDeadDrop = null;
                    _mixData.PickupDeadDrop = null;
                }

                MelonLogger.Msg("[MixQuest] Cleaned up dead drop event handlers");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[MixQuest] Error while cleaning up dead drops: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // New method to check if we need to remind player to pick up products
        private void CheckForPickupReminder()
        {
            // Only send reminder if quest is in ReadyForPickup state and player hasn't picked up yet
            if (_mixData.State == MixQuestState.ReadyForPickup && !_mixData.ProductPickedUp && !_pickupReminderSent)
            {
                // Calculate how long it's been since the product was ready
                TimeSpan timeSinceReady = GetCurrentDateTime() - _mixData.FinishTime;

                // Send reminder after 2+ days
                if (timeSinceReady.TotalDays >= 2)
                {
                    if (_mixer != null)
                    {
                        string reminderText;

                        if (_mixData.HasMultipleProducts)
                        {
                            reminderText = $"Hey boss, just a reminder that your refined {_mixData.GetProductNamesList()} are still waiting for pickup at the dead drop. " +
                                $"Don't leave them sitting around too long, you know how it is.";
                        }
                        else
                        {
                            reminderText = $"Hey boss, just a reminder that your refined {_mixData.ProductName} is still waiting for pickup at the dead drop. " +
                                $"Don't leave it sitting around too long, you know how it is.";
                        }

                        _mixer.SendTextMessage(reminderText);
                        _pickupReminderSent = true;

                        MelonLogger.Msg("[MixQuest] Sent pickup reminder message");
                    }
                }
            }
        }

        // Helper method to test the package type system
        private void TestPackageTypeDetection()
        {
            MelonLogger.Msg("[MixQuest] Testing package type detection:");

            // Define test cases
            string[] testPackages = { "baggie", "jar", "brick", "Unknown" };

            foreach (var pkg in testPackages)
            {
                try
                {
                    int quantity = GetProductPerPackage(pkg);
                    MelonLogger.Msg($"{pkg}: {quantity} units per package");
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"Error testing {pkg}: {ex.Message}");
                }
            }
        }

        private int GetProductPerPackage(string packageType)
        {
            if (string.IsNullOrEmpty(packageType)) return 1;

            // Try to find the packaging definition by name
            try
            {
                var packagingDef = ItemManager.GetItemDefinition(packageType.ToLower()) as PackagingDefinition;
                if (packagingDef != null)
                {
                    // Get the actual quantity from the packaging definition
                    return packagingDef.Quantity;
                }
            }
            catch (Exception)
            {
                // If item not found, fall back to defaults
            }

            // Fall back to default values if definition not found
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

            // Default to 1 if unknown
            return 1;
        }

        // Helper method to get the current date time
        private DateTime GetCurrentDateTime()
        {
            return DateTime.Now; // Use system time as a fallback
        }
    }
}