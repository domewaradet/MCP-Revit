using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    /// <summary>
    /// Tag All — category + tag-family picker dialog, then places tags.
    /// Shows ALL categories that have a loaded tag family (greyed out if no
    /// elements are visible in the view), matching Revit's native behaviour.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class TagAllCommand : IExternalCommand
    {
        // ── Comprehensive element-category list ───────────────────────────────
        // Ordered: Architectural → Structural → MEP
        private static readonly Dictionary<string, BuiltInCategory> ElementCategories =
            new()
            {
                // ── Architectural ──────────────────────────────────────────────
                { "Walls",                          BuiltInCategory.OST_Walls                },
                { "Doors",                          BuiltInCategory.OST_Doors                },
                { "Windows",                        BuiltInCategory.OST_Windows              },
                { "Rooms",                          BuiltInCategory.OST_Rooms                },
                { "Columns",                        BuiltInCategory.OST_Columns              },
                { "Floors",                         BuiltInCategory.OST_Floors               },
                { "Ceilings",                       BuiltInCategory.OST_Ceilings             },
                { "Roofs",                          BuiltInCategory.OST_Roofs                },
                { "Stairs",                         BuiltInCategory.OST_Stairs               },
                { "Railings",                       BuiltInCategory.OST_Railings             },
                { "Ramps",                          BuiltInCategory.OST_Ramps                },
                { "Casework",                       BuiltInCategory.OST_Casework             },
                { "Furniture",                      BuiltInCategory.OST_Furniture            },
                { "Furniture Systems",              BuiltInCategory.OST_FurnitureSystems     },
                { "Curtain Panels",                 BuiltInCategory.OST_CurtainWallPanels    },
                { "Curtain Wall Mullions",          BuiltInCategory.OST_CurtainWallMullions  },
                { "Generic Models",                 BuiltInCategory.OST_GenericModel         },
                { "Parking",                        BuiltInCategory.OST_Parking              },
                { "Site",                           BuiltInCategory.OST_Site                 },
                // ── Structural ─────────────────────────────────────────────────
                { "Structural Columns",             BuiltInCategory.OST_StructuralColumns    },
                { "Structural Framing",             BuiltInCategory.OST_StructuralFraming    },
                { "Structural Foundations",         BuiltInCategory.OST_StructuralFoundation },
                { "Structural Area Reinforcement",  BuiltInCategory.OST_AreaRein             },
                { "Structural Path Reinforcement",  BuiltInCategory.OST_PathRein             },
                { "Rebar",                          BuiltInCategory.OST_Rebar                },
                // ── MEP ────────────────────────────────────────────────────────
                { "Mechanical Equipment",           BuiltInCategory.OST_MechanicalEquipment  },
                { "Plumbing Fixtures",              BuiltInCategory.OST_PlumbingFixtures     },
                { "Electrical Equipment",           BuiltInCategory.OST_ElectricalEquipment  },
                { "Electrical Fixtures",            BuiltInCategory.OST_ElectricalFixtures   },
                { "Lighting Fixtures",              BuiltInCategory.OST_LightingFixtures     },
                { "Lighting Devices",               BuiltInCategory.OST_LightingDevices      },
                { "Sprinklers",                     BuiltInCategory.OST_Sprinklers           },
                { "Fire Alarm Devices",             BuiltInCategory.OST_FireAlarmDevices     },
                { "Communication Devices",          BuiltInCategory.OST_CommunicationDevices },
                { "Data Devices",                   BuiltInCategory.OST_DataDevices          },
                { "Security Devices",               BuiltInCategory.OST_SecurityDevices      },
                { "Air Terminals",                  BuiltInCategory.OST_DuctTerminal         },
                { "Pipes",                          BuiltInCategory.OST_PipeCurves           },
                { "Pipe Fittings",                  BuiltInCategory.OST_PipeFitting          },
                { "Pipe Accessories",               BuiltInCategory.OST_PipeAccessory        },
                { "Ducts",                          BuiltInCategory.OST_DuctCurves           },
                { "Duct Fittings",                  BuiltInCategory.OST_DuctFitting          },
                { "Duct Accessories",               BuiltInCategory.OST_DuctAccessory        },
                { "Flex Pipes",                     BuiltInCategory.OST_FlexPipeCurves       },
                { "Flex Ducts",                     BuiltInCategory.OST_FlexDuctCurves       },
                { "Cable Trays",                    BuiltInCategory.OST_CableTray            },
                { "Conduits",                       BuiltInCategory.OST_Conduit              },
            };

        // Default-checked categories in the dialog
        private static readonly HashSet<string> DefaultChecked =
            new() { "Doors", "Windows", "Rooms" };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType is ViewType.ProjectBrowser or ViewType.Schedule)
            {
                TaskDialog.Show("Tag All", "Please open a floor plan or section view first.");
                return Result.Cancelled;
            }

            // ── Collect all loaded tag family symbols ──────────────────────
            var tagSymbolsByAnnotCat = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(fs => fs.Category?.CategoryType == CategoryType.Annotation)
                .GroupBy(fs => fs.Category.Name)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(fs => new TagFamilyItem
                    {
                        Name = $"{fs.Family.Name} : {fs.Name}",
                        Id   = fs.Id.IntegerValue
                    }).ToList());

            // ── Build category items ───────────────────────────────────────
            // Show: categories that have a loaded tag family (count may be 0 → greyed)
            //   OR: categories that have elements in view (even if no tag family yet)
            var categoryItems = new List<CategoryItem>();

            foreach (var kvp in ElementCategories)
            {
                // Element count in this view
                int count;
                try
                {
                    count = new FilteredElementCollector(doc, view.Id)
                        .OfCategory(kvp.Value)
                        .WhereElementIsNotElementType()
                        .GetElementCount();
                }
                catch { count = 0; }

                // Find matching tag families
                string tagCatName = TagCategoryName(kvp.Key);
                tagSymbolsByAnnotCat.TryGetValue(tagCatName, out var tagFamilies);

                // Partial-name fallback (e.g. "Structural Column Tags")
                if (tagFamilies == null || tagFamilies.Count == 0)
                {
                    tagFamilies = tagSymbolsByAnnotCat
                        .Where(t => t.Key.Contains(kvp.Key.TrimEnd('s')))
                        .SelectMany(t => t.Value)
                        .ToList();
                }

                bool hasTagFamily = tagFamilies != null && tagFamilies.Count > 0;
                bool hasElements  = count > 0;

                // Skip only when BOTH zero (no point showing)
                if (!hasTagFamily && !hasElements) continue;

                categoryItems.Add(new CategoryItem
                {
                    Name              = kvp.Key,
                    Count             = count,
                    IsEnabled         = hasElements,            // grey out if nothing in view
                    IsChecked         = hasElements && DefaultChecked.Contains(kvp.Key),
                    TagFamilies       = tagFamilies ?? new List<TagFamilyItem>(),
                    SelectedTagFamily = tagFamilies?.FirstOrDefault()
                });
            }

            if (categoryItems.Count == 0)
            {
                TaskDialog.Show("Tag All", "No taggable elements or tag families found.");
                return Result.Cancelled;
            }

            // ── Show dialog ───────────────────────────────────────────────
            var dlg = new CategorySelectDialog(categoryItems);
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            var dlgResult = dlg.GetResult();
            if (!dlgResult.Confirmed || dlgResult.Categories.Count == 0)
            {
                TaskDialog.Show("Tag All", "No categories selected.");
                return Result.Cancelled;
            }

            // ── Collect bounding boxes for collision avoidance ────────────
            var allBBoxes = new FilteredElementCollector(doc, view.Id)
                .WhereElementIsNotElementType()
                .Select(e => e.get_BoundingBox(view))
                .Where(bb => bb != null)
                .ToList();

            int    viewScale = view.Scale > 0 ? view.Scale : 100;
            var    placer    = new TagPlacer(viewScale, allBBoxes);
            double offsetFt  = dlgResult.OffsetMm / 304.8;

            // ── Place tags ────────────────────────────────────────────────
            int total = 0;
            using (var tx = new Transaction(doc, "Tag All Elements"))
            {
                tx.Start();

                foreach (var catItem in dlgResult.Categories)
                {
                    if (!ElementCategories.TryGetValue(catItem.Name, out var bic)) continue;

                    ElementId tagTypeId = ResolveTagTypeId(doc, catItem, bic);

                    var elems = new FilteredElementCollector(doc, view.Id)
                        .OfCategory(bic)
                        .WhereElementIsNotElementType()
                        .ToList();

                    foreach (var elem in elems)
                    {
                        try
                        {
                            var center = GetElementCenter(elem, view);
                            if (center == null) continue;

                            var tagPt = placer.FindPosition(center, offsetFt);

                            var tag = IndependentTag.Create(
                                doc, view.Id,
                                new Reference(elem),
                                dlgResult.HasLeader,
                                TagMode.TM_ADDBY_CATEGORY,
                                TagOrientation.Horizontal,
                                tagPt);

                            if (tagTypeId != null && tagTypeId != ElementId.InvalidElementId)
                                try { tag.ChangeTypeId(tagTypeId); } catch { }

                            total++;
                        }
                        catch { /* element not taggable, skip */ }
                    }
                }

                tx.Commit();
            }

            TaskDialog.Show("Tag All",
                total > 0
                    ? $"Placed {total} tag(s)."
                    : "No tags placed. Make sure tag families are loaded.");

            return Result.Succeeded;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static ElementId ResolveTagTypeId(Document doc, CategoryItem item, BuiltInCategory bic)
        {
            if (item.SelectedTagFamily != null && item.SelectedTagFamily.Id > 0)
                return new ElementId(item.SelectedTagFamily.Id);

            string tagCatName = TagCategoryName(item.Name);
            var sym = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .FirstOrDefault(fs =>
                    fs.Category?.Name == tagCatName ||
                    fs.Category?.Name?.Contains(item.Name.TrimEnd('s')) == true);

            return sym?.Id ?? ElementId.InvalidElementId;
        }

        /// <summary>Map element category name → annotation tag category name.</summary>
        private static string TagCategoryName(string n) => n switch
        {
            // Structural
            "Structural Columns"            => "Structural Column Tags",
            "Structural Framing"            => "Structural Framing Tags",
            "Structural Foundations"        => "Structural Foundation Tags",
            "Structural Area Reinforcement" => "Structural Area Reinforcement Tags",
            "Structural Path Reinforcement" => "Structural Path Reinforcement Tags",
            "Rebar"                         => "Structural Rebar Tags",
            // MEP
            "Mechanical Equipment"          => "Mechanical Equipment Tags",
            "Electrical Equipment"          => "Electrical Equipment Tags",
            "Electrical Fixtures"           => "Electrical Fixture Tags",
            "Lighting Fixtures"             => "Lighting Fixture Tags",
            "Lighting Devices"              => "Lighting Device Tags",
            "Fire Alarm Devices"            => "Fire Alarm Device Tags",
            "Communication Devices"         => "Communication Device Tags",
            "Data Devices"                  => "Data Device Tags",
            "Security Devices"              => "Security Device Tags",
            "Air Terminals"                 => "Air Terminal Tags",
            "Pipe Fittings"                 => "Pipe Fitting Tags",
            "Pipe Accessories"              => "Pipe Accessory Tags",
            "Duct Fittings"                 => "Duct Fitting Tags",
            "Duct Accessories"              => "Duct Accessory Tags",
            "Flex Pipes"                    => "Flex Pipe Tags",
            "Flex Ducts"                    => "Flex Duct Tags",
            "Cable Trays"                   => "Cable Tray Tags",
            "Conduits"                      => "Conduit Tags",
            // Architectural
            "Furniture Systems"             => "Furniture System Tags",
            "Curtain Panels"                => "Curtain Panel Tags",
            "Curtain Wall Mullions"         => "Curtain Wall Mullion Tags",
            "Generic Models"                => "Generic Model Tags",
            "Plumbing Fixtures"             => "Plumbing Fixture Tags",
            // Default pattern: "Doors" → "Door Tags", "Walls" → "Wall Tags"
            _                               => n.TrimEnd('s') + " Tags"
        };

        private static XYZ GetElementCenter(Element elem, View view)
        {
            var bb = elem.get_BoundingBox(view) ?? elem.get_BoundingBox(null);
            if (bb != null) return (bb.Min + bb.Max) / 2;
            if (elem.Location is LocationPoint lp) return lp.Point;
            if (elem.Location is LocationCurve lc) return lc.Curve.Evaluate(0.5, true);
            return null;
        }
    }
}
