using System;
using System.Collections.Generic;
using System.Linq;

namespace RateController.Classes.Isobus
{
    // ISOBUS mode products (RC_Isobus_Mode_Design.md § 10.3): RC product n = channel n. AOG-TaskController's
    // rate_assignments.json is the only record of which element is on which channel: RC reads it from the implement
    // list (0xF6) and sets it with 0xF7. Per product RC keeps only its own settings and the identities (NAME / element
    // / DDI) of the elements last seen on it (profile prop IsobusElements_<n>); a product with stored identities stays
    // reserved for them while their implement is away. A new element (Auto) goes back to the product that has its
    // identity, else to the first free product, else None ("5 max"). Runs on the UI thread (clsTaskControllerRate's tick).
    public class clsIsobusProducts
    {
        private const string IdentityKey = "IsobusElements_";
        private const int AskAgainMs = 3000;        // an element still Auto this long after its 0xF7: send it again

        private readonly clsImplementList List;
        private readonly Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte> SetSource;
        private readonly int RateProducts = Props.MaxProducts - 2;      // the last two are fans
        private readonly List<string>[] Identities;
        private readonly Dictionary<string, (DateTime Time, int Product)> Asked = new Dictionary<string, (DateTime, int)>();
        private ushort[] cChannelDDI;

        public clsIsobusProducts(clsImplementList ImplementList, Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte> Assign)
        {
            List = ImplementList;
            SetSource = Assign;
            cChannelDDI = new ushort[RateProducts];
            Identities = new List<string>[RateProducts];
            for (int i = 0; i < RateProducts; i++)
            {
                string Stored = Props.GetProp(IdentityKey + i.ToString());
                Identities[i] = Stored.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            }
        }

        /// <summary>The rate DDI of the elements on this product's channel (mode Source n in the last complete list),
        /// 0 = none. Kept while the list is stale, so a lost 0xF6 doesn't hand control back.</summary>
        public ushort ChannelDDI(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts ? cChannelDDI[ProductID] : (ushort)0;
        }

        public void Update()
        {
            if (List.Generation >= 0)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();

                // elements on each product now
                ushort[] DDIs = new ushort[RateProducts];
                List<string>[] OnProduct = new List<string>[RateProducts];
                for (int i = 0; i < RateProducts; i++) OnProduct[i] = new List<string>();
                foreach (var E in Elements)
                {
                    if (E.Mode == clsImplementList.AssignMode.Source && E.Source >= 1 && E.Source <= RateProducts)
                    {
                        int n = E.Source - 1;
                        if (DDIs[n] == 0) DDIs[n] = E.DDI;
                        OnProduct[n].Add(E.Key);
                    }
                }
                cChannelDDI = DDIs;

                if (List.Fresh)
                {
                    UpdateIdentities(OnProduct);
                    PlaceNewElements(Elements, OnProduct);
                    FollowNames(Elements, OnProduct);
                }
            }
        }

        // a product with elements on it stores exactly those; an element now on another product leaves every other store;
        // a product with none keeps its store (its implement is away)
        private void UpdateIdentities(List<string>[] OnProduct)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                List<string> NewStore;
                if (OnProduct[i].Count > 0)
                {
                    NewStore = new List<string>(OnProduct[i]);
                }
                else
                {
                    NewStore = Identities[i].Where(K => !OnProduct.Where((L, j) => j != i).Any(L => L.Contains(K))).ToList();
                }
                SetIdentities(i, NewStore);
            }
        }

        private void PlaceNewElements(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            DateTime Now = DateTime.Now;
            int Implements = Elements.Select(E => E.Name).Distinct().Count();

            foreach (var E in Elements)
            {
                if (E.Mode == clsImplementList.AssignMode.Auto && !E.Applying
                    && (!Asked.TryGetValue(E.Key, out var Last) || (Now - Last.Time).TotalMilliseconds >= AskAgainMs))
                {
                    int Target = -1;
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Identities[i].Contains(E.Key)) Target = i;
                    }

                    bool Free = false;
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Identities[i].Count == 0 && OnProduct[i].Count == 0 && !PendingOn(i, E.Key, Now))
                        {
                            Target = i;
                            Free = true;
                        }
                    }

                    if (Target >= 0)
                    {
                        SetSource(E, clsImplementList.AssignMode.Source, (byte)(Target + 1));
                        Asked[E.Key] = (Now, Target);
                        SetUp(Target, E, Free, Implements);
                        if (!Identities[Target].Contains(E.Key)) SetIdentities(Target, Identities[Target].Concat(new[] { E.Key }).ToList());
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " on product " + (Target + 1).ToString() + (Free ? " (new)" : ""));
                    }
                    else
                    {
                        SetSource(E, clsImplementList.AssignMode.None, 0);
                        Asked[E.Key] = (Now, -1);
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " not placed, " + RateProducts.ToString() + " products max");
                    }
                }
            }

            // forget answered asks
            foreach (string Key in Asked.Keys.ToList())
            {
                if (!Elements.Any(E => E.Key == Key && E.Mode == clsImplementList.AssignMode.Auto)) Asked.Remove(Key);
            }
        }

        // a product just given to another element, whose Source hasn't shown in the list yet
        private bool PendingOn(int Product, string Key, DateTime Now)
        {
            return Asked.Any(A => A.Key != Key && A.Value.Product == Product && (Now - A.Value.Time).TotalMilliseconds < AskAgainMs);
        }

        // enabled, a unit of the element's type (per area) and, on a free product, a name from the element
        private void SetUp(int ProductID, clsImplementList.ImplementElement E, bool Free, int Implements)
        {
            clsProduct Prd = Core.Products.Item(ProductID);
            Prd.Enabled = true;

            if (Prd.QuantityDDI != E.DDI)
            {
                switch (E.DDI)
                {
                    case 1: Prd.QuantityUnit = Props.UseMetric ? QuantityUnits.Litres : QuantityUnits.GallonsUS; break;
                    case 6: Prd.QuantityUnit = Props.UseMetric ? QuantityUnits.Kg : QuantityUnits.Lbs; break;
                    case 11: Prd.QuantityUnit = QuantityUnits.Seeds; break;
                }
            }
            if (Free || Prd.CoverageUnits > 1) Prd.CoverageUnits = (byte)(Props.UseMetric ? 1 : 0);

            if (Free) Prd.ProductName = NameFor(E, Implements);
            Prd.Save();
        }

        // one implement: the element's name (the VT's product name on our board); several: the implement's name too
        private static string NameFor(clsImplementList.ImplementElement E, int Implements)
        {
            string Designator = E.Designator != "" ? E.Designator : "Element " + E.Element.ToString();
            return Implements > 1 && E.ImplementName != ""
                ? Core.Tls.ClipText(E.ImplementName, 9) + " " + Designator
                : Designator;
        }

        // the VT owns the product name (Products_Sections_Modules_Design.md § 1): a product with elements on it takes
        // its first element's name whenever that changes, e.g. renamed on the VT (a name typed in RC is replaced)
        private void FollowNames(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            int Implements = Elements.Select(E => E.Name).Distinct().Count();
            for (int i = 0; i < RateProducts; i++)
            {
                if (OnProduct[i].Count > 0)
                {
                    var E = Elements.FirstOrDefault(El => El.Key == OnProduct[i][0]);
                    if (E != null)
                    {
                        string Name = Core.Tls.ClipText(NameFor(E, Implements), 20);    // as the ProductName setter, so it's stable
                        clsProduct Prd = Core.Products.Item(i);
                        if (Prd.ProductName != Name)
                        {
                            Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (i + 1).ToString() + " name \"" + Prd.ProductName + "\" -> \"" + Name + "\"");
                            Prd.ProductName = Name;
                            Prd.Save();
                        }
                    }
                }
            }
        }

        private void SetIdentities(int ProductID, List<string> Keys)
        {
            if (!Keys.SequenceEqual(Identities[ProductID]))
            {
                Identities[ProductID] = Keys;
                Props.SetProp(IdentityKey + ProductID.ToString(), string.Join(";", Keys));
            }
        }

        private static string Label(clsImplementList.ImplementElement E)
        {
            return (E.ImplementName != "" ? E.ImplementName : "Implement " + E.ImplementNumber.ToString()) + " / " + E.Designator
                + " (DDI " + E.DDI.ToString() + ")";
        }
    }
}
