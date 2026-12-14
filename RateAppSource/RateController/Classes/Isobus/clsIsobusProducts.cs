using RateController.Language;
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
        private const string ReconfiguredKey = "IsobusReconfigured_";
        private const string SeparateKey = "IsobusSeparate_";      // outputs the operator said are on separate booms (§ 6)
        private const int AskAgainMs = 3000;        // an element still Auto this long after its 0xF7: send it again

        /// <summary>One row of the Assign page: a module output on the list, or a stored one whose module is away.</summary>
        public class AssignRow
        {
            public string Key;
            public string Label;            // "Module: output"
            public int Product = -1;        // 0-4, -1 = none
            public string State = "";
            public bool Connected;
            public bool Locked;             // applying: assignment locked
            public int Share = -1;          // % of the product's rate, -1 = not known (module away)
            public string Note = "";        // assigned, share above 0, not applying it (§ 7 item 4)
        }

        private readonly clsImplementList List;
        private readonly Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte, byte> SetSource;
        private readonly string[] cNotes;       // per product, the note last logged
        private readonly int RateProducts = Props.MaxProducts - 2;      // the last two are fans
        private readonly List<string>[] Identities;
        private readonly Dictionary<string, (DateTime Time, int Product)> Asked = new Dictionary<string, (DateTime, int)>();

        // Auto chosen outside RC (the TC's VT rate sources page): an element seen with a source or None that comes back as
        // Auto while connected. RC never sends Auto, so it is the operator's choice: RC leaves it on Auto (no placing) and
        // counts it on the product it resolves to. Forgotten when it leaves the list or the list goes stale.
        private readonly Dictionary<string, clsImplementList.AssignMode> LastMode = new Dictionary<string, clsImplementList.AssignMode>();
        private readonly HashSet<string> OperatorAuto = new HashSet<string>();
        private readonly bool[] cReconfigured;
        private readonly HashSet<string>[] cSeparate;  // per product: outputs of one module at 100% each, said to be on separate booms
        private ushort[] cChannelDDI;
        private readonly string[] cDvpSeen;     // per product, the DVP text | scale (or "none") last followed (Units_Plan.md § 11)
        private readonly string[] cDvpUnknown;  // per product, the last DVP noted as fitting no unit

        public clsIsobusProducts(clsImplementList ImplementList, Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte, byte> Assign)
        {
            List = ImplementList;
            SetSource = Assign;
            cChannelDDI = new ushort[RateProducts];
            cNotes = Enumerable.Repeat("", RateProducts).ToArray();
            cDvpSeen = Enumerable.Repeat("", RateProducts).ToArray();
            cDvpUnknown = Enumerable.Repeat("", RateProducts).ToArray();
            Identities = new List<string>[RateProducts];
            cReconfigured = new bool[RateProducts];
            cSeparate = new HashSet<string>[RateProducts];
            for (int i = 0; i < RateProducts; i++)
            {
                string Stored = Props.GetProp(IdentityKey + i.ToString());
                Identities[i] = Stored.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                cReconfigured[i] = bool.TryParse(Props.GetProp(ReconfiguredKey + i.ToString()), out bool rc) && rc;
                cSeparate[i] = new HashSet<string>(Props.GetProp(SeparateKey + i.ToString()).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            }
        }

        /// <summary>Assign page, Save: the operator said these outputs (one module, 100% each) are on separate booms;
        /// not asked again until one of them moves or its share changes.</summary>
        public void KeepSeparate(int ProductID, IEnumerable<string> Keys)
        {
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                cSeparate[ProductID].UnionWith(Keys);
                Props.SetProp(SeparateKey + ProductID.ToString(), string.Join(";", cSeparate[ProductID]));
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " separate booms: " + string.Join(", ", Keys));
            }
        }

        // an output moved or its share changed: its separate-booms answer no longer holds
        private void ForgetSeparate(string Key)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                if (cSeparate[i].Remove(Key)) Props.SetProp(SeparateKey + i.ToString(), string.Join(";", cSeparate[i]));
            }
        }

        /// <summary>The product's module came back changed (an output gone or its rate type changed, § 10 e): settings
        /// kept, VR off until the operator presses Checked on the Assign page.</summary>
        public bool Reconfigured(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts && cReconfigured[ProductID];
        }

        /// <summary>Assign page, Checked: the operator has looked at a changed product. Outputs of its connected modules
        /// that are gone are forgotten, so the change isn't found again. Rx requests start again if VR is on.</summary>
        public void Checked(int ProductID)
        {
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();
                SetIdentities(ProductID, Identities[ProductID].Where(K => Elements.Any(E => E.Key == K) || !ModuleConnected(K, Elements)).ToList());
                SetReconfigured(ProductID, false);
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " checked");
            }
        }

        /// <summary>The Assign page's rows: every output on the list, then stored outputs whose module is away.</summary>
        public List<AssignRow> Rows()
        {
            List<AssignRow> Result = new List<AssignRow>();
            List<clsImplementList.ImplementElement> Elements = List.Elements();
            bool AllInUse = Enumerable.Range(0, RateProducts).All(i => Identities[i].Count > 0 || cChannelDDI[i] != 0);

            // products whose shares are wrong as they stand (e.g. two outputs of one module at 100% each, from before the
            // same-module rule): their outputs show "Check shares" until fixed
            var NoChange = new Dictionary<string, int>();
            bool[] BadShares = Enumerable.Range(0, RateProducts).Select(i => CheckShares(i, NoChange, NoChange, out _, out string Q, out _) != "" || Q != "").ToArray();

            foreach (var E in Elements)
            {
                AssignRow Row = new AssignRow { Key = E.Key, Label = ModuleLabel(E), Connected = true, Locked = E.Applying };
                if (E.Mode == clsImplementList.AssignMode.Source && E.Source >= 1 && E.Source <= RateProducts)
                {
                    Row.Product = E.Source - 1;
                    Row.Share = E.Share;
                    Row.Note = NoteFor(E, Elements, out _);
                }

                if (E.Applying) Row.State = "Working: assignment locked";
                else if (Row.Product >= 0 && cReconfigured[Row.Product]) Row.State = "Changed: check settings";
                else if (E.Mode == clsImplementList.AssignMode.Auto && OperatorAuto.Contains(E.Key))
                {
                    Row.State = ProductOf(E) >= 0 ? "Auto (product " + E.Resolved.ToString() + ")" : "Auto";   // chosen on the VT
                }
                else if (E.Mode == clsImplementList.AssignMode.Auto) Row.State = "Assigning";
                else if (E.Mode == clsImplementList.AssignMode.None) Row.State = AllInUse ? RateProducts.ToString() + " max" : "Not assigned";
                else if (Row.Product >= 0 && BadShares[Row.Product]) Row.State = "Check shares";
                else if (E.Disabled) Row.State = "Disabled on VT";
                else if (Row.Note != "") Row.State = "Not in use";
                Result.Add(Row);
            }

            for (int i = 0; i < RateProducts; i++)
            {
                foreach (string K in Identities[i])
                {
                    if (!Elements.Any(E => E.Key == K))
                    {
                        Result.Add(new AssignRow { Key = K, Label = StoredLabel(K, Elements), Product = i, Connected = false,
                            State = cReconfigured[i] ? "Changed: check settings" : "Not connected" });
                    }
                }
            }
            return Result;
        }

        /// <summary>Whether an output can go on a product now: "" or why not (not connected, applying, another rate type).</summary>
        public string CanAssign(string Key, int ProductID)
        {
            string Result = "";
            var E = List.Elements().FirstOrDefault(El => El.Key == Key);
            if (E == null || ProductID < 0 || ProductID >= RateProducts)
            {
                Result = "Module not connected.";
            }
            else if (E.Applying)
            {
                Result = "Module working: assignment locked.";
            }
            else
            {
                ushort ProductDDI = cChannelDDI[ProductID];
                if (ProductDDI == 0) ProductDDI = Identities[ProductID].Select(KeyDDI).FirstOrDefault(D => D != 0);
                if (ProductDDI != 0 && ProductDDI != E.DDI)
                {
                    Result = "Product Group " + (ProductID + 1).ToString() + " is " + RateTypeName(ProductDDI) + "; this output is " + RateTypeName(E.DDI) + ".";
                }
            }
            return Result;
        }

        /// <summary>The rate type of a rate DDI, for messages: volume (1), mass (6), seeds (11).</summary>
        private static string RateTypeName(ushort DDI)
        {
            string Result;
            switch (DDI)
            {
                case 1: Result = "volume"; break;
                case 6: Result = "mass"; break;
                case 11: Result = "seeds"; break;
                default: Result = "DDI " + DDI.ToString(); break;
            }
            return Result;
        }

        /// <summary>Assign page: put an output on a product (0xF7 Source). Refused while its module is applying, or when
        /// the product holds outputs of another rate type. Share: its % (0-100), else 100 (AOG-TC's default on a change
        /// of source). Returns "" or why it was refused.</summary>
        public string Assign(string Key, int ProductID, int Share = -1)
        {
            string Result = CanAssign(Key, ProductID);
            List<clsImplementList.ImplementElement> Elements = List.Elements();
            var E = Elements.FirstOrDefault(El => El.Key == Key);
            if (Result == "" && E != null)
            {
                // the operator chose this product: keep its name and units (never set up as free)
                bool Moves = E.Mode != clsImplementList.AssignMode.Source || E.Source != ProductID + 1;
                if (Moves || (Share >= 0 && Share != E.Share)) ForgetSeparate(Key);
                SetSource(E, clsImplementList.AssignMode.Source, (byte)(ProductID + 1),
                    Share >= 0 && Share <= 100 ? (byte)Share : clsTaskControllerRate.ShareKeep);
                SetUp(ProductID, E, false, Elements.Select(El => El.Name).Distinct().Count());
                for (int i = 0; i < RateProducts; i++)
                {
                    if (i != ProductID && Identities[i].Contains(Key)) SetIdentities(i, Identities[i].Where(K => K != Key).ToList());
                }
                if (!Identities[ProductID].Contains(Key)) SetIdentities(ProductID, Identities[ProductID].Concat(new[] { Key }).ToList());
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " assigned to product " + (ProductID + 1).ToString());
            }
            return Result;
        }

        /// <summary>Assign page: take an output off its product (0xF7 None) and forget it there. A stored output whose
        /// module is away is only forgotten, so its product is free for a new module. Returns "" or why it was refused.</summary>
        public string Unassign(string Key)
        {
            string Result = "";
            var E = List.Elements().FirstOrDefault(El => El.Key == Key);
            if (E != null && E.Applying)
            {
                Result = "Module working: assignment locked.";
            }
            else
            {
                if (E != null)
                {
                    SetSource(E, clsImplementList.AssignMode.None, 0, clsTaskControllerRate.ShareKeep);
                    Asked[Key] = (DateTime.Now, -1);
                }
                ForgetSeparate(Key);
                for (int i = 0; i < RateProducts; i++)
                {
                    if (Identities[i].Contains(Key))
                    {
                        SetIdentities(i, Identities[i].Where(K => K != Key).ToList());
                        if (Identities[i].Count == 0) SetReconfigured(i, false);
                    }
                }
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Key + " unassigned" + (E == null ? " (not connected, forgotten)" : ""));
            }
            return Result;
        }

        /// <summary>The rate DDI of the elements on this product's channel (mode Source n in the last complete list),
        /// 0 = none. Kept while the list is stale, so a lost 0xF6 doesn't hand control back.</summary>
        public ushort ChannelDDI(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts ? cChannelDDI[ProductID] : (ushort)0;
        }

        // ---- shares (Products_Sections_Modules_Design.md § 3, § 6) ----

        /// <summary>Checks a product's shares as they will be after Save: the outputs on it now, less those moving off,
        /// plus those moving on (Moves: key → product, -1 = unassign), with Shares (key → %) where given, else their
        /// current share, 100 for one that moves. Every share 100 (side by side) or a total of exactly 100 (same strip).
        /// Refused only while a module of the product is away and a share on it changes (its share isn't known): returns
        /// why, else "". Anything else odd is the operator's call (§ 6): Question asks it, "" when none. Two or more outputs
        /// of one module all at 100% are right only on separate booms (RC can't tell from the list): asked unless the
        /// operator already said so for those outputs; SeparateKeys are those outputs, to keep with KeepSeparate on yes.
        /// Arrangement: what the shares make of the product, to confirm to the operator ("Product Group 1: side by side,
        /// 100% + 100%."); "" when refused or with fewer than two connected outputs.</summary>
        public string CheckShares(int ProductID, IDictionary<string, int> Moves, IDictionary<string, int> Shares, out string Arrangement,
            out string Question, out List<string> SeparateKeys)
        {
            string Result = "";
            Arrangement = "";
            Question = "";
            SeparateKeys = new List<string>();
            List<clsImplementList.ImplementElement> Elements = List.Elements();
            List<int> Final = new List<int>();
            List<clsImplementList.ImplementElement> On = new List<clsImplementList.ImplementElement>();
            bool ShareChanged = false;
            foreach (var E in Elements)
            {
                int Now = E.Mode == clsImplementList.AssignMode.Source && E.Source >= 1 && E.Source <= RateProducts ? E.Source - 1 : -1;
                bool Moving = Moves.TryGetValue(E.Key, out int To) && To != Now;
                int After = Moving ? To : Now;
                if (After == ProductID)
                {
                    int Share = Moving ? 100 : E.Share;
                    if (Shares.TryGetValue(E.Key, out int S))
                    {
                        Share = S;
                        ShareChanged = true;
                    }
                    Final.Add(Share);
                    On.Add(E);
                }
            }
            bool Away = Identities[ProductID].Any(K => !Elements.Any(E => E.Key == K));

            // two or more outputs of one module, all at 100%: separate booms (side by side) or one boom (the rate twice,
            // as on our board: every Bin under its one Boom). Only the operator knows; asked once per set of outputs.
            // Final is in On's order.
            var AllAt100 = On.GroupBy(E => E.Name).FirstOrDefault(G => G.Count() > 1 && G.All(E => Final[On.IndexOf(E)] == 100)
                && !G.All(E => cSeparate[ProductID].Contains(E.Key)));
            string Shown = string.Join(" + ", Final.Select(S => S.ToString() + "%"));
            string Product = "Product Group " + (ProductID + 1).ToString();     // the Assign page's term
            int Total = Final.Sum();

            if (Away && ShareChanged)
            {
                Result = Product + ": a module is not connected.\nIts shares can't be changed.";
            }
            else if (AllAt100 != null)
            {
                SeparateKeys = AllAt100.Select(E => E.Key).ToList();
                Question = Product + ": " + string.Join(" + ", AllAt100.Select(E => E.Designator != "" ? E.Designator : "Output " + E.Element.ToString()))
                    + " at 100% each.\nAre they on separate booms (their own sections)?\nOn the same boom the rate is applied twice.\n\n"
                    + "OK: separate booms, save.\nCancel: change the shares.";
            }
            else if (Final.Count > 0 && !Final.All(S => S == 100) && Total != 100)
            {
                Question = Product + ": shares total " + Total.ToString() + "%.\nThe group would apply " + Total.ToString() + "% of its rate.\n\n"
                    + "OK: save anyway.\nCancel: change the shares.";
            }

            if (Result == "" && Final.Count > 1)
            {
                // a total of 100 = one strip; every share 100 = side by side (different modules, or separate booms)
                string Kind = Total == 100 ? "same strip" : (Final.All(S => S == 100) ? "side by side" : "total " + Total.ToString() + "%");
                Arrangement = Product + ": " + Kind + ", " + Shown + ".";
            }
            return Result;
        }

        /// <summary>A share change for an output on a product (0xF7 with its source unchanged): allowed while applying,
        /// AOG-TC sends it at once. Check the product with CheckShares first.</summary>
        public void SetShare(string Key, int Share)
        {
            var E = List.Elements().FirstOrDefault(El => El.Key == Key);
            if (E != null && E.Mode == clsImplementList.AssignMode.Source && Share >= 0 && Share <= 100 && Share != E.Share)
            {
                ForgetSeparate(Key);
                SetSource(E, clsImplementList.AssignMode.Source, E.Source, (byte)Share);
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " share " + E.Share.ToString() + "% -> " + Share.ToString() + "%");
            }
        }

        // the connected outputs on a product, in list order
        private List<clsImplementList.ImplementElement> OnProductNow(int ProductID, List<clsImplementList.ImplementElement> Elements)
        {
            return Elements.Where(E => E.Mode == clsImplementList.AssignMode.Source && E.Source == ProductID + 1).ToList();
        }

        /// <summary>Switch tank shows: two or more modules on the product, on the same strip (a share below 100), every
        /// module of it connected.</summary>
        public bool CanSwitchTank(int ProductID)
        {
            bool Result = false;
            if (ProductID >= 0 && ProductID < RateProducts && List.Fresh)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();
                var On = OnProductNow(ProductID, Elements);
                Result = On.Count >= 2 && On.Any(E => E.Share < 100) && Identities[ProductID].All(K => Elements.Any(E => E.Key == K));
            }
            return Result;
        }

        /// <summary>Switch tank (Assign page, § 3): the shares that switch it, 100% to the output after the one with the
        /// largest share (list order, round), 0% to the rest (key → share; empty when it can't switch). Manual only, no
        /// chaining. The page stages them; Save sends them as share changes, decreases first, so a moment can be short
        /// but never double. Next: the output that gets 100%.</summary>
        public Dictionary<string, int> SwitchTankShares(int ProductID, out string Next)
        {
            var Result = new Dictionary<string, int>();
            Next = "";
            if (CanSwitchTank(ProductID))
            {
                var On = OnProductNow(ProductID, List.Elements());
                int Current = 0;
                for (int i = 1; i < On.Count; i++) if (On[i].Share > On[Current].Share) Current = i;
                var To = On[(Current + 1) % On.Count];
                foreach (var E in On) Result[E.Key] = E.Key == To.Key ? 100 : 0;
                Next = To.Key;
            }
            return Result;
        }

        /// <summary>The product's note (§ 7 item 4): its assigned modules with a share above 0 that aren't applying it,
        /// e.g. "Boom R disabled on VT: 40% not applied" or "Boom R not in use: 40% not applied" (refused or no reply);
        /// with every output of the product disabled on its VT, "Disabled on VT". "" when none. Short: the run screen's
        /// name line ("Boom R disabled on VT", "Disabled on VT"). Changes are logged to the PGN log.</summary>
        public string ShareNote(int ProductID, out string Short)
        {
            string Result = "";
            Short = "";
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();
                var On = OnProductNow(ProductID, Elements);
                if (On.Count > 0 && On.All(E => E.Disabled))
                {
                    Result = "Disabled on VT";
                    Short = Result;
                }
                else
                {
                    List<string> Shorts = new List<string>();
                    List<string> Notes = new List<string>();
                    foreach (var E in On)
                    {
                        string Note = NoteFor(E, Elements, out string S);
                        if (Note != "")
                        {
                            Notes.Add(Note);
                            Shorts.Add(S);
                        }
                    }
                    Result = string.Join("; ", Notes);
                    Short = Shorts.Count > 0 ? Shorts[0] : "";
                }
                if (Result != cNotes[ProductID])
                {
                    cNotes[ProductID] = Result;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + (Result == "" ? " all modules in use" : " " + Result));
                }
            }
            return Result;
        }

        // one output's note: on a product with other outputs, share above 0, disabled on its VT (158 = 3) or Rx state
        // refused (AOG-TC RxState 3: refused, turned 158 off, or no reply). Alone on its product: ShareNote's "Disabled on
        // VT", or the Rx cases.
        private string NoteFor(clsImplementList.ImplementElement E, List<clsImplementList.ImplementElement> Elements, out string Short)
        {
            string Result = "";
            Short = "";
            const byte RxRefused = 3;
            if (E.Mode == clsImplementList.AssignMode.Source && E.Share > 0 && (E.Disabled || E.RxState == RxRefused)
                && Elements.Count(El => El.Mode == clsImplementList.AssignMode.Source && El.Source == E.Source) > 1)
            {
                // two outputs of one module on the product (Cart: Front + Cart: Rear): name the output too
                bool TwoOutputs = Elements.Count(El => El.Mode == clsImplementList.AssignMode.Source && El.Source == E.Source && El.Name == E.Name) > 1;
                string Module = TwoOutputs ? ModuleLabel(E) : (E.ImplementName != "" ? E.ImplementName : "Module " + E.ImplementNumber.ToString());
                Short = Module + (E.Disabled ? " disabled on VT" : " not in use");
                Result = Short + ": " + (E.Share < 100 ? E.Share.ToString() + "% not applied" : "its sections not applied");
            }
            return Result;
        }
        public void Update()
        {
            if (List.Generation >= 0)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();
                bool Fresh = List.Fresh;
                if (Fresh)
                {
                    TrackOperatorAuto(Elements);
                }
                else
                {
                    LastMode.Clear();       // AOG-TC gone: an element seen again is new
                    OperatorAuto.Clear();
                }

                // elements on each product now (an operator's Auto on the product it resolves to)
                ushort[] DDIs = new ushort[RateProducts];
                List<string>[] OnProduct = new List<string>[RateProducts];
                for (int i = 0; i < RateProducts; i++) OnProduct[i] = new List<string>();
                foreach (var E in Elements)
                {
                    int Product = ProductOf(E);
                    if (Product >= 0)
                    {
                        if (DDIs[Product] == 0) DDIs[Product] = E.DDI;
                        OnProduct[Product].Add(E.Key);
                    }
                }
                cChannelDDI = DDIs;

                if (Fresh)
                {
                    FindReconfigured(Elements);
                    UpdateIdentities(OnProduct);
                    PlaceNewElements(Elements, OnProduct);
                    FollowNames(Elements, OnProduct);
                    DvpChanged();       // records the DVPs seen
                    FollowUnits();
                }
                else if (DvpChanged())
                {
                    FollowUnits();      // a DVP arrived or changed (re-upload after a unit change on the implement)
                }
            }
        }

        // § 10 e: a product's stored output is missing while its module is connected (the DDOP changed: the output gone or
        // its rate type changed). The product is marked changed and gets no Rx request until checked (clsProduct.VariableRate,
        // the global VR stays as it is); the output that replaced it on the same element is put back on it by PlaceNewElements.
        private void FindReconfigured(List<clsImplementList.ImplementElement> Elements)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                if (!cReconfigured[i] && Identities[i].Any(K => !Elements.Any(E => E.Key == K) && ModuleConnected(K, Elements)))
                {
                    SetReconfigured(i, true);
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (i + 1).ToString() + " module changed, no Rx until checked");
                }
            }
        }

        // the stored output's module (its NAME) is on the list
        private static bool ModuleConnected(string Key, List<clsImplementList.ImplementElement> Elements)
        {
            return ParseKey(Key, out ulong Name, out _, out _) && Elements.Any(E => E.Name == Name);
        }

        // Key = NAME (16 hex) / element / DDI (clsImplementList.ImplementElement.Key)
        private static bool ParseKey(string Key, out ulong Name, out ushort Element, out ushort DDI)
        {
            Name = 0;
            Element = 0;
            DDI = 0;
            string[] Parts = Key.Split('/');
            return Parts.Length == 3 && ulong.TryParse(Parts[0], System.Globalization.NumberStyles.HexNumber, null, out Name)
                && ushort.TryParse(Parts[1], out Element) && ushort.TryParse(Parts[2], out DDI);
        }

        private static ushort KeyDDI(string Key)
        {
            return ParseKey(Key, out _, out _, out ushort DDI) ? DDI : (ushort)0;
        }

        // "Module: output" (Products_Sections_Modules_Design.md § 1)
        private static string ModuleLabel(clsImplementList.ImplementElement E)
        {
            string Module = E.ImplementName != "" ? E.ImplementName : "Module " + E.ImplementNumber.ToString();
            string Output = E.Designator != "" ? E.Designator : "Output " + E.Element.ToString();
            return Module + ": " + Output;
        }

        // a stored output whose module is away: its module's name if another of its outputs is on the list
        private static string StoredLabel(string Key, List<clsImplementList.ImplementElement> Elements)
        {
            string Result = Key;
            if (ParseKey(Key, out ulong Name, out ushort Element, out _))
            {
                var Same = Elements.FirstOrDefault(E => E.Name == Name);
                string Module = Same != null && Same.ImplementName != "" ? Same.ImplementName : "Module " + (Name & 0xFFFFFF).ToString("X6");
                Result = Module + ": output " + Element.ToString();
            }
            return Result;
        }

        private void SetReconfigured(int ProductID, bool Value)
        {
            if (cReconfigured[ProductID] != Value)
            {
                cReconfigured[ProductID] = Value;
                Props.SetProp(ReconfiguredKey + ProductID.ToString(), Value.ToString());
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

        // the product an element is on: its chosen source, or for an operator's Auto the product it resolves to; -1 = none
        private int ProductOf(clsImplementList.ImplementElement E)
        {
            int Result = -1;
            if (E.Mode == clsImplementList.AssignMode.Source && E.Source >= 1 && E.Source <= RateProducts)
            {
                Result = E.Source - 1;
            }
            else if (E.Mode == clsImplementList.AssignMode.Auto && OperatorAuto.Contains(E.Key) && E.Resolved >= 1 && E.Resolved <= RateProducts)
            {
                Result = E.Resolved - 1;
            }
            return Result;
        }

        // an element seen with a source or None that is now Auto: set outside RC (RC never sends Auto), left on Auto
        private void TrackOperatorAuto(List<clsImplementList.ImplementElement> Elements)
        {
            foreach (var E in Elements)
            {
                if (E.Mode == clsImplementList.AssignMode.Auto)
                {
                    if (LastMode.TryGetValue(E.Key, out var Was) && Was != clsImplementList.AssignMode.Auto && OperatorAuto.Add(E.Key))
                    {
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " set to Auto outside RC, left on Auto");
                    }
                }
                else
                {
                    OperatorAuto.Remove(E.Key);
                }
                LastMode[E.Key] = E.Mode;
            }
            foreach (string Key in LastMode.Keys.ToList())
            {
                if (!Elements.Any(E => E.Key == Key))
                {
                    LastMode.Remove(Key);
                    OperatorAuto.Remove(Key);
                }
            }
        }

        private void PlaceNewElements(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            DateTime Now = DateTime.Now;
            int Implements = Elements.Select(E => E.Name).Distinct().Count();

            foreach (var E in Elements)
            {
                if (E.Mode == clsImplementList.AssignMode.Auto && !OperatorAuto.Contains(E.Key) && !E.Applying
                    && (!Asked.TryGetValue(E.Key, out var Last) || (Now - Last.Time).TotalMilliseconds >= AskAgainMs))
                {
                    int Target = -1;
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Identities[i].Contains(E.Key)) Target = i;
                    }

                    // § 10 e: a changed output (same module and element, its stored identity gone) goes back on its
                    // product, which is marked changed with VR off (FindReconfigured)
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Identities[i].Any(K => ParseKey(K, out ulong N, out ushort El, out _) && N == E.Name && El == E.Element
                            && !Elements.Any(X => X.Key == K)))
                        {
                            Target = i;
                            SetIdentities(i, Identities[i].Where(K => !(ParseKey(K, out ulong N, out ushort El, out _) && N == E.Name && El == E.Element)).ToList());
                        }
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
                        SetSource(E, clsImplementList.AssignMode.Source, (byte)(Target + 1), clsTaskControllerRate.ShareKeep);
                        Asked[E.Key] = (Now, Target);
                        SetUp(Target, E, Free, Implements);
                        if (!Identities[Target].Contains(E.Key)) SetIdentities(Target, Identities[Target].Concat(new[] { E.Key }).ToList());
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E) + " on product " + (Target + 1).ToString() + (Free ? " (new)" : ""));
                    }
                    else
                    {
                        SetSource(E, clsImplementList.AssignMode.None, 0, clsTaskControllerRate.ShareKeep);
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

        // enabled, a unit of the element's type (per area) and, on a free product, a name from the element. A free
        // product gets its quantity and coverage units together from the metric setting (L/ha, US gal/ac, ...), so
        // a mixed pair such as L/ac can't come from here.
        private void SetUp(int ProductID, clsImplementList.ImplementElement E, bool Free, int Implements)
        {
            clsProduct Prd = Core.Products.Item(ProductID);
            Prd.Enabled = true;
            if (Free) Prd.ProductName = NameFor(E, Implements);

            if (UnitsFor(Prd, E.DDI, Free, out byte Coverage, out QuantityUnits Unit))
            {
                ApplyUnits(ProductID, Coverage, Unit);      // saves
            }
            else
            {
                Prd.Save();     // units wait for the channel's DVP: FollowUnits sets them when it arrives
            }
        }

        // the unit the implement presents its rate in (its DVP, 0xF5 bytes 29+, Units_Plan.md § 11): the scale is matched
        // against every unit of the DDI's type per ha and per ac (shown = raw x scale), within 0.5 %. The scale decides, not
        // the text, so another maker's "gal/ac" or "l/ha" is read right too. False when there's no DVP or no unit fits.
        private static bool UnitsFromDvp(int ProductID, ushort DDI, out byte Coverage, out QuantityUnits Unit)
        {
            bool Result = false;
            Coverage = 1;
            Unit = QuantityUnits.Litres;
            if (Core.TCrate != null && Core.TCrate.ImplementDvp(ProductID, out float Scale, out _))
            {
                double RawPerIso = DDI == 6 ? 100 : (DDI == 11 ? 0.1 : 10000);     // raw per L, kg or seed per ha
                foreach (QuantityUnits U in Enum.GetValues(typeof(QuantityUnits)))
                {
                    if (!Result && clsProduct.UnitDDI(U) == DDI)
                    {
                        for (byte c = 0; c <= 1 && !Result; c++)
                        {
                            double Expected = 1.0 / (RawPerIso * clsProduct.UnitFactor(U, 0)) / (c == 0 ? 2.47105 : 1);
                            if (Math.Abs(Scale / Expected - 1) < 0.005)
                            {
                                Coverage = c;
                                Unit = U;
                                Result = true;
                            }
                        }
                    }
                }
            }
            return Result;
        }

        // the units of a product on a module with this rate DDI: the implement's DVP first (any pair, e.g. L/ac); else the
        // VT's units (Language Command, via AOG-TC 0xF5 byte 28) when known; else a free product or one not per area takes
        // the metric setting, an existing one keeps its own. False = wait (an existing product only): its channel hasn't
        // reported since the change, or still carries a DVP of the old type (the ~1 s after a re-upload). Taking the VT's
        // units then would put the product on a unit the real DVP converts from a second later (Units_Plan.md § 11). A free
        // product takes a unit at once: its type must be right from the start.
        private static bool UnitsFor(clsProduct Prd, ushort DDI, bool Free, out byte Coverage, out QuantityUnits Unit)
        {
            bool Result = true;
            if (!UnitsFromDvp(Prd.ID, DDI, out Coverage, out Unit))
            {
                if (Free || (ActualsMatched(Prd.ID) && !HasDvp(Prd.ID)))
                {
                    UnitsFromVt(Prd, DDI, Free, out Coverage, out Unit);
                }
                else
                {
                    Result = false;
                }
            }
            return Result;
        }

        // without a DVP: the VT's units when known (quantity and coverage as a pair), else the metric setting or the
        // product's own
        private static void UnitsFromVt(clsProduct Prd, ushort DDI, bool Free, out byte Coverage, out QuantityUnits Unit)
        {
            int Area = 3, Volume = 3, Mass = 3;
            bool Known = Core.TCrate != null && Core.TCrate.VtUnits(out Area, out Volume, out Mass);

            if (Known && Area <= 1) Coverage = (byte)(Area == 0 ? 1 : 0);
            else if (Free || Prd.CoverageUnits > 1) Coverage = (byte)(Props.UseMetric ? 1 : 0);
            else Coverage = Prd.CoverageUnits;
            bool PerHa = Coverage == 1;

            Unit = Prd.QuantityUnit;
            bool NewType = Free || Prd.QuantityDDI != DDI;
            switch (DDI)
            {
                case 1:
                    if (Known && Volume <= 2) Unit = Volume == 0 ? QuantityUnits.Litres : (Volume == 1 ? QuantityUnits.GallonsImp : QuantityUnits.GallonsUS);
                    else if (NewType) Unit = PerHa ? QuantityUnits.Litres : QuantityUnits.GallonsUS;
                    break;

                case 6:
                    if (Known && Mass <= 2)
                    {
                        bool Metric = Mass == 0;
                        bool IsMetric = Prd.QuantityUnit == QuantityUnits.Kg || Prd.QuantityUnit == QuantityUnits.Tonnes;
                        if (NewType || Metric != IsMetric) Unit = Metric ? QuantityUnits.Kg : QuantityUnits.Lbs;     // tonnes kept when metric
                    }
                    else if (NewType)
                    {
                        Unit = PerHa ? QuantityUnits.Kg : QuantityUnits.Lbs;
                    }
                    break;

                case 11:
                    if (NewType || (Unit != QuantityUnits.Seeds && Unit != QuantityUnits.Seeds1000)) Unit = QuantityUnits.Seeds;
                    break;
            }
        }

        // a product's units changed: the map's zone rates for it are converted so the applied rate stays the same
        // (50 L/ha becomes 5.35 US gal/ac); the sidecar is rewritten by Save. A change of type (volume / mass / count)
        // converts nothing: a volume can't become a mass, so the map, tank and applied keep their numbers (the product
        // is marked changed, § 10 e, for the operator to set them).
        private static void ApplyUnits(int ProductID, byte Coverage, QuantityUnits Unit)
        {
            clsProduct Prd = Core.Products.Item(ProductID);
            if (Prd.CoverageUnits != Coverage || Prd.QuantityUnit != Unit)
            {
                string Was = Prd.RateUnitText();
                bool SameType = Prd.QuantityDDI == clsProduct.UnitDDI(Unit);
                double Old = SameType ? PerHaFactor(Prd) : 0;
                double OldQuantity = SameType ? Prd.QuantityFactor : 0;
                Prd.CoverageUnits = Coverage;
                Prd.QuantityUnit = Unit;
                double New = PerHaFactor(Prd);
                double NewQuantity = Prd.QuantityFactor;
                if (Old > 0 && New > 0 && Math.Abs(Old / New - 1) > 1e-9)
                {
                    RateMap.MapController.ScaleProductRates(ProductID, Old / New);
                    RateMap.MapController.RateCollector?.ScaleProduct(ProductID, Old / New, Prd.RateUnitText());   // the job's readings held now
                }

                // the tank and the quantities applied: the same amounts in the new unit (Units_Plan.md § 11)
                double QuantityScale = (OldQuantity > 0 && NewQuantity > 0) ? OldQuantity / NewQuantity : 1;
                bool QuantityChanged = Math.Abs(QuantityScale - 1) > 1e-9;
                if (QuantityChanged) Prd.ScaleQuantities(QuantityScale);

                string Now = Prd.RateUnitText();
                Props.WriteActivityLog("ISOBUS product " + (ProductID + 1).ToString() + " units " + Was + " -> " + Now
                    + (!SameType ? ", type changed: map, tank and applied not converted"
                        : (Old > 0 && New > 0 ? ", map rates x " + (Old / New).ToString("G6") : "")
                          + (QuantityChanged ? ", tank and applied x " + QuantityScale.ToString("G6") : "")));
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " units " + Was + " -> " + Now);
            }
            Prd.Save();
        }

        // one rate unit of the product in base units (L, kg, seeds) per hectare; 0 = not per area
        private static double PerHaFactor(clsProduct Prd)
        {
            return Prd.CoverageUnits > 1 ? 0 : Prd.QuantityFactor * (Prd.CoverageUnits == 0 ? 2.47105 : 1);
        }

        // each product with a module follows its implement's units (Units_Plan.md § 11): its DVP, else the VT's units, map
        // rates, tank and applied converted. RC's metric setting follows the first DVP's area (ha = metric), else the VT's.
        // A channel whose matched 0xF5 hasn't arrived yet (RC starting, or the ~1 s after a DDOP re-upload when the
        // implement list comes first) is left as it is: without it, no DVP can't be told from not yet, and the units
        // would bounce through the VT's. The VT's units are used only for a channel whose 0xF5 carries no DVP at all; a DVP
        // that fits no unit of the channel's type (the frame from before a type change, ~1 s, or another maker's unit RC
        // doesn't know) changes nothing.
        private void FollowUnits()
        {
            bool AnyDvp = false;
            bool DvpMetric = true;
            int Channels = 0;
            bool AllWithoutDvp = true;      // every channel has reported, none with a DVP
            for (int i = 0; i < RateProducts; i++)
            {
                if (cChannelDDI[i] != 0)
                {
                    Channels++;
                    if (!ActualsMatched(i) || HasDvp(i)) AllWithoutDvp = false;
                    if (!AnyDvp && UnitsFromDvp(i, cChannelDDI[i], out byte DvpCoverage, out _))
                    {
                        AnyDvp = true;
                        DvpMetric = DvpCoverage == 1;
                    }
                }
            }

            bool Known = AnyDvp;
            bool Metric = DvpMetric;
            if (!Known && Channels > 0 && AllWithoutDvp && Core.TCrate != null && Core.TCrate.VtUnits(out int Area, out _, out _) && Area <= 1)
            {
                Known = true;
                Metric = Area == 0;
            }
            if (Known && Props.UseMetric != Metric)
            {
                Props.UseMetric = Metric;
                Props.WriteActivityLog("ISOBUS: metric " + (Metric ? "on" : "off") + (AnyDvp ? ", from the implement" : ", from the VT"));
            }

            for (int i = 0; i < RateProducts; i++)
            {
                if (cChannelDDI[i] != 0)
                {
                    clsProduct Prd = Core.Products.Item(i);
                    if (ActualsMatched(i))
                    {
                        bool Follow = true;
                        if (!UnitsFromDvp(i, cChannelDDI[i], out byte Coverage, out QuantityUnits Unit))
                        {
                            if (!HasDvp(i))
                            {
                                UnitsFromVt(Prd, cChannelDDI[i], false, out Coverage, out Unit);
                            }
                            else
                            {
                                Follow = false;
                                LogUnknownDvp(i);
                            }
                        }
                        if (Follow && (Prd.CoverageUnits != Coverage || Prd.QuantityUnit != Unit)) ApplyUnits(i, Coverage, Unit);
                    }
                }
            }
        }

        // the product's channel has a fresh 0xF5 with elements: its DVP (or that it has none) is known
        private static bool ActualsMatched(int ProductID)
        {
            return Core.TCrate != null && Core.TCrate.ImplementStatus(ProductID, out bool Matched, out _, out _, out _, out _, out _) && Matched;
        }

        // the channel's 0xF5 carries a DVP (whether or not RC knows its unit)
        private static bool HasDvp(int ProductID)
        {
            return Core.TCrate != null && Core.TCrate.ImplementDvp(ProductID, out _, out _);
        }

        // a DVP that fits no unit of the channel's type: noted once per text in the PGN log (the stale frame before a type
        // change clears within a second; one that stays is another maker's unit RC doesn't know)
        private void LogUnknownDvp(int ProductID)
        {
            if (Core.TCrate != null && Core.TCrate.ImplementDvp(ProductID, out float Scale, out string Text))
            {
                string Key = Text + "|" + Scale.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                if (Key != cDvpUnknown[ProductID])
                {
                    cDvpUnknown[ProductID] = Key;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " DVP \"" + Text + "\" x " + Scale.ToString("G6")
                        + " fits no unit of DDI " + cChannelDDI[ProductID].ToString() + ", units kept");
                }
            }
        }

        // a product's channel reported for the first time, or its DVP changed (the implement re-uploaded its DDOP, e.g. a
        // unit change on the VT at master off): true once per change, so the units follow without waiting for the next
        // implement list
        private bool DvpChanged()
        {
            bool Result = false;
            for (int i = 0; i < RateProducts; i++)
            {
                string Text = "";
                if (cChannelDDI[i] != 0 && ActualsMatched(i))
                {
                    Text = "none";
                    if (Core.TCrate.ImplementDvp(i, out float Scale, out string DvpText))
                    {
                        Text = DvpText + "|" + Scale.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                if (Text != "" && Text != cDvpSeen[i])
                {
                    cDvpSeen[i] = Text;
                    Result = true;
                }
            }
            return Result;
        }

        // one implement: the element's name (the VT's product name on our board); several: the implement's name too
        private static string NameFor(clsImplementList.ImplementElement E, int Implements)
        {
            string Designator = E.Designator != "" ? E.Designator : "Element " + E.Element.ToString();
            return Implements > 1 && E.ImplementName != ""
                ? Core.Tls.ClipText(E.ImplementName, 9) + " " + Designator
                : Designator;
        }

        // the VT owns the product name (Products_Sections_Modules_Design.md § 1): a product takes the names of the
        // elements on it whenever they change, e.g. renamed on the VT (a name typed in RC is replaced): one element its
        // name, several all of them ("PD1 + PD2", so "PD2 on product 1. PD1" can't happen). A free product (no element on
        // it and none stored for a module that is away) goes back to "Product n", not the name of the element that left.
        private void FollowNames(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            int Implements = Elements.Select(E => E.Name).Distinct().Count();
            for (int i = 0; i < RateProducts; i++)
            {
                string Name = "";
                if (OnProduct[i].Count > 0)
                {
                    List<string> Names = OnProduct[i].Select(K => Elements.FirstOrDefault(El => El.Key == K))
                        .Where(E => E != null).Select(E => NameFor(E, Implements)).Distinct().ToList();
                    Name = string.Join(" + ", Names);
                }
                else if (Identities[i].Count == 0)
                {
                    Name = Lang.lgProduct + " " + (i + 1).ToString();
                }

                if (Name != "")
                {
                    Name = Core.Tls.ClipText(Name, 20);    // as the ProductName setter, so it's stable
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
