using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using S1API.Products;

namespace TheMixerMod.Utils
{
    /// <summary>
    /// Utility class to validate products for mixing operations
    /// </summary>
    public static class ProductValidator
    {
        // List of valid raw product IDs that can be mixed
        private static readonly string[] ValidRawProductIds = new string[]
        {
            "ogkush",
            "sourdiesel",
            "greencrack",
            "granddaddypurple",
            "meth",
            "cocaine"
        };

        /// <summary>
        /// Checks if a product is a valid raw product for mixing
        /// </summary>
        /// <param name="productId">The product ID to check</param>
        /// <returns>True if the product is a valid raw product for mixing</returns>
        public static bool IsValidRawProduct(string productId)
        {
            if (string.IsNullOrEmpty(productId))
                return false;

            return ValidRawProductIds.Contains(productId.ToLower());
        }

        /// <summary>
        /// Checks if a product is a valid raw product for mixing
        /// </summary>
        /// <param name="product">The product instance to check</param>
        /// <returns>True if the product is a valid raw product for mixing</returns>
        public static bool IsValidRawProduct(ProductInstance product)
        {
            if (product == null || product.Definition == null)
                return false;

            return IsValidRawProduct(product.Definition.ID);
        }

        /// <summary>
        /// Checks if a product definition is a valid raw product for mixing
        /// </summary>
        /// <param name="definition">The product definition to check</param>
        /// <returns>True if the product is a valid raw product for mixing</returns>
        public static bool IsValidRawProduct(ProductDefinition definition)
        {
            if (definition == null)
                return false;

            return IsValidRawProduct(definition.ID);
        }

        /// <summary>
        /// Finds a better product of the same type as the provided product
        /// </summary>
        /// <param name="productId">The base product ID</param>
        /// <returns>An improved product definition of the same type, or null if none found</returns>
        public static ProductDefinition FindImprovedProduct(string productId)
        {
            // First verify this is a valid raw product
            if (!IsValidRawProduct(productId))
            {
                MelonLogger.Warning($"[ProductValidator] Product {productId} is not a valid raw product for mixing");
                return null;
            }

            // Find the base product definition
            var baseDef = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID.ToLower() == productId.ToLower());

            // If direct lookup fails, try to find the product using our fallback method
            if (baseDef == null)
            {
                MelonLogger.Warning($"[ProductValidator] Could not find product definition for ID: {productId} through direct lookup, trying fallback methods");
                baseDef = GetProductDefinitionByID(productId);
                
                if (baseDef == null)
                {
                    MelonLogger.Error($"[ProductValidator] All attempts to find product definition for ID: {productId} failed");
                    return null;
                }
                
                MelonLogger.Msg($"[ProductValidator] Successfully found product {baseDef.Name} (ID: {baseDef.ID}) using fallback methods");
            }

            // Special handling for known product improvements
            string productIdLower = productId.ToLower();
            // Debug: Log all discovered products to see what's available
            MelonLogger.Msg($"[ProductValidator] DEBUG: Found {ProductManager.DiscoveredProducts.Length} total discovered products");
            foreach (var product in ProductManager.DiscoveredProducts)
            {
                MelonLogger.Msg($"[ProductValidator] DEBUG: Product: {product.Name} (ID: {product.ID}), Type: {product.GetType().Name}, Price: ${product.Price}");
            }

            // First try to determine type by ID
            Type productType = null;

            if (productIdLower == "meth")
            {
                productType = typeof(MethDefinition);
                MelonLogger.Msg($"[ProductValidator] Identified as MethDefinition by ID");
            }
            else if (new[] { "ogkush", "sourdiesel", "greencrack", "granddaddypurple" }.Contains(productIdLower))
            {
                productType = typeof(WeedDefinition);
                MelonLogger.Msg($"[ProductValidator] Identified as WeedDefinition by ID");
            }
            else if (productIdLower == "cocaine")
            {
                productType = typeof(CocaineDefinition);
                MelonLogger.Msg($"[ProductValidator] Identified as CocaineDefinition by ID");
            }

            // If ID check failed, try direct type checking
            if (productType == null)
            {
                if (baseDef is WeedDefinition)
                {
                    productType = typeof(WeedDefinition);
                    MelonLogger.Msg($"[ProductValidator] Identified as WeedDefinition by type check");
                }
                else if (baseDef is MethDefinition)
                {
                    productType = typeof(MethDefinition);
                    MelonLogger.Msg($"[ProductValidator] Identified as MethDefinition by type check");
                }
                else if (baseDef is CocaineDefinition)
                {
                    productType = typeof(CocaineDefinition);
                    MelonLogger.Msg($"[ProductValidator] Identified as CocaineDefinition by type check");
                }
                else
                {
                    MelonLogger.Warning($"[ProductValidator] Could not determine product type for {baseDef.Name} (ID: {baseDef.ID})");
                    return null;
                }
            }

            // Find all products of the same type using direct type checking
            var sameTypeProducts = new List<ProductDefinition>();

            try
            {
                if (productType == typeof(WeedDefinition))
                {
                    sameTypeProducts = ProductManager.DiscoveredProducts
                        .Where(p => p != null && (p is WeedDefinition || IsWeedProduct(p)))
                        .ToList();

                    MelonLogger.Msg($"[ProductValidator] Found {sameTypeProducts.Count} WeedDefinition products");
                }
                else if (productType == typeof(MethDefinition))
                {
                    sameTypeProducts = ProductManager.DiscoveredProducts
                        .Where(p => p != null && (p is MethDefinition || IsMethProduct(p)))
                        .ToList();

                    MelonLogger.Msg($"[ProductValidator] Found {sameTypeProducts.Count} MethDefinition products");
                }
                else if (productType == typeof(CocaineDefinition))
                {
                    sameTypeProducts = ProductManager.DiscoveredProducts
                        .Where(p => p != null && (p is CocaineDefinition || IsCocaineProduct(p)))
                        .ToList();

                    MelonLogger.Msg($"[ProductValidator] Found {sameTypeProducts.Count} CocaineDefinition products");
                }
                else
                {
                    // If we couldn't determine the type, at least try to find a better product by price
                    sameTypeProducts = ProductManager.DiscoveredProducts
                        .Where(p => p != null && p.Price > baseDef.Price)
                        .ToList();
                    
                    MelonLogger.Msg($"[ProductValidator] Falling back to price-based comparison, found {sameTypeProducts.Count} products with higher price");
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[ProductValidator] Error finding products of the same type: {ex.Message}");
                
                // In case of error, just return the base product
                if (baseDef != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Due to error, returning original product: {baseDef.Name}");
                    return baseDef;
                }
                
                return null;
            }
            
            // If we didn't find any products of the same type, return the base product
            if (sameTypeProducts.Count == 0)
            {
                MelonLogger.Warning($"[ProductValidator] No products of the same type found, returning original product: {baseDef.Name}");
                return baseDef;
            }

            // Log all products of the correct type with detailed info
            MelonLogger.Msg($"[ProductValidator] DEBUG: === SAME TYPE PRODUCTS DETAILS ({productType.Name}) ===");
            foreach (var product in sameTypeProducts)
            {
                MelonLogger.Msg($"[ProductValidator] DEBUG: Same type product: {product.Name} (ID: {product.ID}), Price: ${product.Price}");
            }
            MelonLogger.Msg($"[ProductValidator] DEBUG: Base product details: {baseDef.Name} (ID: {baseDef.ID}), Price: ${baseDef.Price}");
            MelonLogger.Msg($"[ProductValidator] DEBUG: === END SAME TYPE PRODUCTS DETAILS ===");

            // Find better products by price
            var betterProducts = new List<ProductDefinition>();
            
            try
            {
                betterProducts = sameTypeProducts
                    .Where(p => p != null && p.ID != baseDef.ID) // Not the same product
                    .Where(p => p.Price > baseDef.Price) // Higher value
                    .OrderByDescending(p => p.Price) // Sort by price (highest first)
                    .ToList();

                MelonLogger.Msg($"[ProductValidator] Found {betterProducts.Count} better products of the same type");

                // Log detailed pricing comparison
                MelonLogger.Msg($"[ProductValidator] DEBUG: === PRICE COMPARISON DETAILS ===");
                foreach (var product in sameTypeProducts.Where(p => p != null))
                {
                    bool isSameID = product.ID == baseDef.ID;
                    bool isHigherPrice = product.Price > baseDef.Price;
                    MelonLogger.Msg($"[ProductValidator] DEBUG: Comparing: {product.Name} (ID: {product.ID}), " +
                                   $"Same ID: {isSameID}, Higher Price: {isHigherPrice}, " +
                                   $"Price diff: ${product.Price - baseDef.Price}");
                }
                MelonLogger.Msg($"[ProductValidator] DEBUG: === END PRICE COMPARISON DETAILS ===");
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[ProductValidator] Error finding better products: {ex.Message}");
                // In case of error, just return the base product
                return baseDef;
            }

            if (betterProducts.Any())
            {
                try
                {
                    var betterProduct = betterProducts.First();
                    MelonLogger.Msg($"[ProductValidator] Found improved product: {betterProduct.Name} (ID: {betterProduct.ID}) with price ${betterProduct.Price} vs ${baseDef.Price}");
                    return betterProduct;
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[ProductValidator] Error accessing better product: {ex.Message}");
                    return baseDef;
                }
            }

            // If we didn't find any better products, check if this is already the highest quality
            try
            {
                if (sameTypeProducts.Any() && 
                    sameTypeProducts.OrderByDescending(p => p.Price).First().Price <= baseDef.Price)
                {
                    // This is already the highest quality version
                    MelonLogger.Msg($"[ProductValidator] Product {baseDef.Name} is already the highest quality version of its type");
                    return baseDef; // Return the same product to indicate it's already high quality
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"[ProductValidator] Error checking if product is highest quality: {ex.Message}");
                return baseDef;
            }

            MelonLogger.Warning($"[ProductValidator] No improved product variant found for {baseDef.Name}");
            
            // Instead of returning null, return the base product as fallback
            MelonLogger.Msg($"[ProductValidator] Returning original product as fallback");
            return baseDef;
        }

        /// <summary>
        /// Finds a better product of the same type as the provided product
        /// </summary>
        /// <param name="baseDef">The base product definition</param>
        /// <returns>An improved product definition of the same type, or null if none found</returns>
        public static ProductDefinition FindImprovedProduct(ProductDefinition baseDef)
        {
            if (baseDef == null)
            {
                MelonLogger.Warning("[ProductValidator] Cannot find improved product for null product definition");
                return null;
            }

            return FindImprovedProduct(baseDef.ID);
        }

        /// <summary>
        /// Check if a product is a weed product
        /// </summary>
        public static bool IsWeedProduct(ProductDefinition product)
        {
            if (product == null) return false;

            // Use direct type check instead of name-based checking
            // This is more reliable than string matching on type names
            return product is WeedDefinition ||
                   new[] { "ogkush", "sourdiesel", "greencrack", "granddaddypurple" }
                       .Contains(product.ID.ToLower());
        }

        /// <summary>
        /// Check if a product is a meth product
        /// </summary>
        public static bool IsMethProduct(ProductDefinition product)
        {
            if (product == null) return false;

            // Use direct type check instead of name-based checking
            return product is MethDefinition ||
                   product.ID.ToLower() == "meth";
        }

        /// <summary>
        /// Check if a product is a cocaine product
        /// </summary>
        public static bool IsCocaineProduct(ProductDefinition product)
        {
            if (product == null) return false;

            // Use direct type check instead of name-based checking
            return product is CocaineDefinition ||
                   product.ID.ToLower() == "cocaine";
        }

        /// <summary>
        /// Gets all available products of a specific type
        /// </summary>
        /// <param name="productType">The type of product to find (weed, meth, or cocaine)</param>
        /// <returns>A list of product definitions of the specified type</returns>
        public static List<ProductDefinition> GetAllProductsOfType(string productType)
        {
            if (string.IsNullOrEmpty(productType))
                return new List<ProductDefinition>();

            productType = productType.ToLower();

            // Get all discovered products
            var allProducts = ProductManager.DiscoveredProducts;

            // Filter by type using direct type checking
            if (productType == "weed")
            {
                return allProducts.Where(p => p is WeedDefinition || IsWeedProduct(p)).ToList();
            }
            else if (productType == "meth")
            {
                return allProducts.Where(p => p is MethDefinition || IsMethProduct(p)).ToList();
            }
            else if (productType == "cocaine")
            {
                return allProducts.Where(p => p is CocaineDefinition || IsCocaineProduct(p)).ToList();
            }

            return new List<ProductDefinition>();
        }

        /// <summary>
        /// Gets all mixable raw products currently available in the game
        /// </summary>
        /// <returns>A list of valid raw product definitions that can be mixed</returns>
        public static List<ProductDefinition> GetAllMixableRawProducts()
        {
            return ProductManager.DiscoveredProducts
                .Where(p => IsValidRawProduct(p))
                .ToList();
        }

        /// <summary>
        /// Validates all products in a dead drop, filtering for only valid raw products
        /// </summary>
        /// <param name="deadDrop">The dead drop to check</param>
        /// <returns>A dictionary mapping product types to lists of product instances and quantities</returns>
        public static Dictionary<Type, List<(ProductInstance Instance, int Quantity)>> ValidateDeadDropProducts(S1API.DeadDrops.DeadDropInstance deadDrop)
        {
            var validProducts = new Dictionary<Type, List<(ProductInstance Instance, int Quantity)>>();

            if (deadDrop?.Storage == null)
                return validProducts;

            var slots = deadDrop.Storage.Slots;

            MelonLogger.Msg($"[ProductValidator] Checking dead drop for valid products, found {slots.Length} slots");

            foreach (var slot in slots)
            {
                try
                {
                    // Check if this is a product
                    if (slot.ItemInstance is ProductInstance product)
                    {
                        MelonLogger.Msg($"[ProductValidator] Found product in dead drop: {product.Definition.Name} (ID: {product.Definition.ID})");

                        // Skip if not a valid raw product
                        if (!IsValidRawProduct(product))
                        {
                            MelonLogger.Msg($"[ProductValidator] Product {product.Definition.Name} is not a valid raw product, skipping");
                            continue;
                        }

                        // Check if this product can be improved
                        var improvedProduct = FindImprovedProduct(product.Definition.ID);
                        if (improvedProduct == null)
                        {
                            MelonLogger.Msg($"[ProductValidator] Product {product.Definition.Name} cannot be improved, skipping");
                            continue;
                        }
                        else if (improvedProduct == product.Definition)
                        {
                            MelonLogger.Msg($"[ProductValidator] Product {product.Definition.Name} is already the highest quality version, skipping");
                            continue;
                        }
                        else
                        {
                            MelonLogger.Msg($"[ProductValidator] Product {product.Definition.Name} can be improved to {improvedProduct.Name}");
                        }

                        // First try to determine type by ID
                        Type productType = null;
                        string productId = product.Definition.ID.ToLower();

                        if (productId == "meth")
                        {
                            productType = typeof(MethDefinition);
                            MelonLogger.Msg($"[ProductValidator] Identified as MethDefinition by ID");
                        }
                        else if (new[] { "ogkush", "sourdiesel", "greencrack", "granddaddypurple" }.Contains(productId))
                        {
                            productType = typeof(WeedDefinition);
                            MelonLogger.Msg($"[ProductValidator] Identified as WeedDefinition by ID");
                        }
                        else if (productId == "cocaine")
                        {
                            productType = typeof(CocaineDefinition);
                            MelonLogger.Msg($"[ProductValidator] Identified as CocaineDefinition by ID");
                        }

                        // If ID check failed, try direct type checking
                        if (productType == null)
                        {
                            try
                            {
                                if (product.Definition is WeedDefinition)
                                {
                                    productType = typeof(WeedDefinition);
                                    MelonLogger.Msg($"[ProductValidator] Identified as WeedDefinition by type check");
                                }
                                else if (product.Definition is MethDefinition)
                                {
                                    productType = typeof(MethDefinition);
                                    MelonLogger.Msg($"[ProductValidator] Identified as MethDefinition by type check");
                                }
                                else if (product.Definition is CocaineDefinition)
                                {
                                    productType = typeof(CocaineDefinition);
                                    MelonLogger.Msg($"[ProductValidator] Identified as CocaineDefinition by type check");
                                }
                                else
                                {
                                    // Fallback to regular type detection if direct check fails
                                    productType = product.Definition.GetType();
                                    MelonLogger.Msg($"[ProductValidator] Using fallback type identification: {productType.Name}");
                                }
                            }
                            catch (Exception ex)
                            {
                                MelonLogger.Error($"[ProductValidator] Error during type checking: {ex.Message}");
                                
                                // Fallback to a generic product type
                                productType = typeof(ProductDefinition);
                                MelonLogger.Msg($"[ProductValidator] Using generic ProductDefinition type as fallback");
                            }
                        }

                        if (!validProducts.ContainsKey(productType))
                        {
                            validProducts[productType] = new List<(ProductInstance, int)>();
                        }

                        validProducts[productType].Add((product, slot.Quantity));
                        MelonLogger.Msg($"[ProductValidator] Added valid product: {product.Definition.Name}, Quantity: {slot.Quantity}");
                    }
                }
                catch (Exception ex)
                {
                    MelonLogger.Error($"[ProductValidator] Error processing product in dead drop: {ex.Message}");
                    // Continue with next slot instead of crashing
                    continue;
                }
            }

            return validProducts;
        }

        /// <summary>
        /// Logs information about the products found in a dead drop
        /// </summary>
        /// <param name="validProducts">Dictionary of product types to instances</param>
        /// <param name="loggerPrefix">Prefix for the log messages</param>
        public static void LogValidatedProducts(Dictionary<Type, List<(ProductInstance Instance, int Quantity)>> validProducts, string loggerPrefix = "[ProductValidator]")
        {
            if (validProducts.Count == 0)
            {
                MelonLogger.Msg($"{loggerPrefix} No valid raw products found in dead drop");
                return;
            }

            MelonLogger.Msg($"{loggerPrefix} Found {validProducts.Count} different valid product types:");

            foreach (var type in validProducts.Keys)
            {
                var instances = validProducts[type];
                int totalQuantity = 0;
                bool isPackaged = false;
                string packagingType = null;

                foreach (var (instance, quantity) in instances)
                {
                    if (instance.IsPackaged)
                    {
                        isPackaged = true;
                        packagingType = instance.AppliedPackaging.Name;
                        totalQuantity += quantity * instance.AppliedPackaging.Quantity;
                    }
                    else
                    {
                        totalQuantity += quantity;
                    }
                }

                // Get a user-friendly type name
                string typeName;
                if (type == typeof(WeedDefinition))
                    typeName = "Weed";
                else if (type == typeof(MethDefinition))
                    typeName = "Meth";
                else if (type == typeof(CocaineDefinition))
                    typeName = "Cocaine";
                else
                    typeName = type.Name.Replace("Definition", "");

                MelonLogger.Msg($"{loggerPrefix} {typeName}: Total {totalQuantity} units, Packaging: {(isPackaged ? packagingType : "None")}");
            }
        }

        /// <summary>
        /// Safely gets a product definition by ID with fallback mechanisms
        /// </summary>
        /// <param name="productId">The product ID to look for</param>
        /// <returns>The product definition or null if not found</returns>
        public static ProductDefinition GetProductDefinitionByID(string productId)
        {
            if (string.IsNullOrEmpty(productId))
            {
                MelonLogger.Warning("[ProductValidator] Cannot find product for null or empty ID");
                return null;
            }

            string productIdLower = productId.ToLower();
            
            // First try direct lookup by ID
            var product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.ID.ToLower() == productIdLower);
                
            if (product != null)
            {
                MelonLogger.Msg($"[ProductValidator] Found product by direct ID lookup: {product.Name} (ID: {product.ID})");
                return product;
            }
            
            // If direct lookup fails, try to find by name
            product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.Name.ToLower() == productIdLower);
                
            if (product != null)
            {
                MelonLogger.Msg($"[ProductValidator] Found product by name: {product.Name} (ID: {product.ID})");
                return product;
            }
            
            // If that fails, try to find by partial name match
            product = ProductManager.DiscoveredProducts
                .FirstOrDefault(p => p.Name.ToLower().Contains(productIdLower) || 
                                   productIdLower.Contains(p.Name.ToLower()));
                
            if (product != null)
            {
                MelonLogger.Msg($"[ProductValidator] Found product by partial name match: {product.Name} (ID: {product.ID})");
                return product;
            }
            
            // Special handling for known product types
            if (productIdLower == "meth")
            {
                // Try to find any meth product
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p is MethDefinition);
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found meth product by type: {product.Name} (ID: {product.ID})");
                    return product;
                }
                
                // Try by name contains "meth"
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p.Name.ToLower().Contains("meth"));
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found meth product by name contains: {product.Name} (ID: {product.ID})");
                    return product;
                }
            }
            else if (new[] { "ogkush", "sourdiesel", "greencrack", "granddaddypurple" }.Contains(productIdLower) || 
                     productIdLower.Contains("weed") || productIdLower.Contains("kush"))
            {
                // Try to find any weed product
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p is WeedDefinition);
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found weed product by type: {product.Name} (ID: {product.ID})");
                    return product;
                }
                
                // Try by name contains common weed terms
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p.Name.ToLower().Contains("weed") || 
                                      p.Name.ToLower().Contains("kush") ||
                                      p.Name.ToLower().Contains("cannabis"));
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found weed product by name contains: {product.Name} (ID: {product.ID})");
                    return product;
                }
            }
            else if (productIdLower == "cocaine")
            {
                // Try to find any cocaine product
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p is CocaineDefinition);
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found cocaine product by type: {product.Name} (ID: {product.ID})");
                    return product;
                }
                
                // Try by name contains "cocaine" or "coke"
                product = ProductManager.DiscoveredProducts
                    .FirstOrDefault(p => p.Name.ToLower().Contains("cocaine") || 
                                      p.Name.ToLower().Contains("coke"));
                    
                if (product != null)
                {
                    MelonLogger.Msg($"[ProductValidator] Found cocaine product by name contains: {product.Name} (ID: {product.ID})");
                    return product;
                }
            }
            
            // Last resort - log all products for debugging
            MelonLogger.Warning($"[ProductValidator] Could not find product definition for ID: {productId}");
            MelonLogger.Msg($"[ProductValidator] Available products ({ProductManager.DiscoveredProducts.Length}):");
            foreach (var p in ProductManager.DiscoveredProducts)
            {
                MelonLogger.Msg($"  - {p.Name} (ID: {p.ID}), Type: {p.GetType().Name}");
            }
            
            return null;
        }
    }
}