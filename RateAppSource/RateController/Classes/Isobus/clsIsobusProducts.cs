using RateController.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RateController.Classes.Isobus
{
    // ISOBUS mode products (RC_Isobus_Mode_Design.md § 10.3, No_Layout_No_Assign_Design.md): RC product n = channel n.
    // AOG-TaskController's rate_assignments.json is the only record of which element is on which channel: RC reads it from
    // the implement list (0xF6). The operator assigns on the TC's VT rate sources page; RC only places (0xF7) outputs
    // nobody has assigned (Auto), each on a product of its own (PlaceNewElements), and never undoes a choice made there.
    // Per product RC keeps its own settings and a record of the outputs last checked on it (NAME / element / DDI, profile
    // prop IsobusElements_<n>). The record is not a hold: any product without outputs can be used. While a product's
    // outputs don't match its record it is changed: no Rx request until the operator checks it on the run screen. Changed
    // is worked out on every list, not stored; only Checked writes the record. Runs on the UI thread
    // (clsTaskControllerRate's tick).
    public class clsIsobusProducts
    {
        private const string IdentityKey = "IsobusElements_";
        private const string AutoKey = "IsobusAuto";    // outputs the operator set to Auto (NAME / element / DDI)
        private const string UnitKey = "IsobusUnit_";   // the product's unit came from an implement or the operator
        private const int AskAgainMs = 3000;        // an element still Auto this long after its 0xF7: send it again
        private const int AutoWaitMs = 3000;        // one on a record and on Auto with no product: wait for AOG-TC to match it

        private readonly clsImplementList List;
        private readonly Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte> SetSource;
        private readonly string[] cNotes;       // per product, the note last logged
        private readonly int RateProducts = Props.MaxProducts - 2;      // the last two are fans
        private readonly List<string>[] Identities;     // per product, its record
        private readonly Dictionary<string, (DateTime Time, int Product)> Asked = new Dictionary<string, (DateTime, int)>();

        // Auto chosen outside RC (the TC's VT rate sources page): an element seen with a source or None that comes back as
        // Auto while connected. RC never sends Auto, so it is the operator's choice: RC leaves it on Auto (no placing) and
        // counts it on the product it resolves to. OperatorAuto holds the ones on the list now; SavedAuto is kept in the
        // profile until the output gets a source or None, so the choice survives a restart, a stale list or a replug.
        private readonly Dictionary<string, clsImplementList.AssignMode> LastMode = new Dictionary<string, clsImplementList.AssignMode>();
        private readonly HashSet<string> OperatorAuto = new HashSet<string>();
        private readonly HashSet<string> SavedAuto;
        private readonly Dictionary<string, DateTime> FirstSeen = new Dictionary<string, DateTime>();   // when it came on the list
        private readonly bool[] cReconfigured;
        private ushort[] cChannelDDI;           // per product, the type of the outputs on it or driven by it now
        private ushort[] cOwnDDI;               // the same without outputs the TC drives by itself on Auto: names and units follow these
        private ushort[] cOfferedDDI;           // per product with nothing on it, the type it is offered to the VT for
        private readonly string[] cDvpSeen;     // per product, the DVP text | scale (or "none") last followed (Units_Plan.md § 11)
        private readonly string[] cDvpUnknown;  // per product, the last DVP noted as fitting no unit

        public clsIsobusProducts(clsImplementList ImplementList, Action<clsImplementList.ImplementElement, clsImplementList.AssignMode, byte> Assign)
        {
            List = ImplementList;
            SetSource = Assign;
            cChannelDDI = new ushort[RateProducts];
            cOwnDDI = new ushort[RateProducts];
            cOfferedDDI = new ushort[RateProducts];
            cNotes = Enumerable.Repeat("", RateProducts).ToArray();
            cDvpSeen = Enumerable.Repeat("", RateProducts).ToArray();
            cDvpUnknown = Enumerable.Repeat("", RateProducts).ToArray();
            Identities = new List<string>[RateProducts];
            cReconfigured = new bool[RateProducts];
            for (int i = 0; i < RateProducts; i++)
            {
                string Stored = Props.GetProp(IdentityKey + i.ToString());
                Identities[i] = Stored.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            SavedAuto = new HashSet<string>(Props.GetProp(AutoKey).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>The product's unit is one that was set, not just the default (Map_Units_Design.md § 2): in ISOBUS mode from an
        /// implement or the operator. A record of outputs counts too: products used before this was saved.</summary>
        public static bool UnitPicked(int ProductID)
        {
            return !Props.IsobusMode || Props.GetProp(UnitKey + ProductID.ToString()) != "" || Props.GetProp(IdentityKey + ProductID.ToString()) != "";
        }

        /// <summary>The operator can pick the product's unit: ISOBUS mode with no output on it now.</summary>
        public static bool CanPickUnit(int ProductID)
        {
            clsIsobusProducts IP = Core.TCrate?.IsobusProducts;
            return Props.IsobusMode && (IP == null || !IP.List.Fresh || IP.ChannelDDI(ProductID) == 0);
        }

        /// <summary>The operator picked the product's unit on the map page; an implement connected later sets its own.</summary>
        public static void PickUnit(int ProductID, byte Coverage, QuantityUnits Unit)
        {
            if (CanPickUnit(ProductID)) ApplyUnits(ProductID, Coverage, Unit);
        }

        private static void UnitIsSet(int ProductID)
        {
            if (Props.GetProp(UnitKey + ProductID.ToString()) == "") Props.SetProp(UnitKey + ProductID.ToString(), "1");
        }

        /// <summary>The product's outputs don't match its record (FindReconfigured): settings kept, VR off until the
        /// operator checks it on the run screen, or the outputs match the record again.</summary>
        public bool Reconfigured(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts && cReconfigured[ProductID];
        }

        /// <summary>The outputs on a product now, one per line for the check dialog, with the implement's number when
        /// several are connected (as on the TC's VT page). Keys: the same outputs, for Checked.</summary>
        public string OutputLines(int ProductID, out List<string> Keys)
        {
            List<clsImplementList.ImplementElement> Elements = List.Elements();
            bool Several = Elements.Select(E => E.Name).Distinct().Count() > 1;
            var On = Elements.Where(E => DrivenOn(E) == ProductID).ToList();
            Keys = On.Select(E => E.Key).ToList();
            return string.Join("\n", On.Select(E => "- " + ModuleLabel(E) + (Several ? " (" + E.ImplementNumber.ToString() + ")" : "")));
        }

        /// <summary>Run screen, "Check: tap", OK: the operator has looked at a changed product. Its record becomes the
        /// outputs on it now, which leave every other product's record. Rx requests start again if VR is on. Shown: the
        /// outputs the dialog listed (OutputLines); if they changed while it was open, nothing is accepted.</summary>
        public void Checked(int ProductID, List<string> Shown)
        {
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                List<string> Now = List.Elements().Where(E => DrivenOn(E) == ProductID).Select(E => E.Key).ToList();
                if (Now.SequenceEqual(Shown))
                {
                    for (int i = 0; i < RateProducts; i++)
                    {
                        if (i != ProductID) SetIdentities(i, Identities[i].Where(K => !Now.Contains(K)).ToList());
                    }
                    SetIdentities(ProductID, Now);
                    cReconfigured[ProductID] = false;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " checked: "
                        + (Now.Count > 0 ? string.Join(", ", Now) : "no outputs"));
                }
                else
                {
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString()
                        + " not checked, its outputs changed while asking");
                }
            }
        }

        /// <summary>The rate DDI of the elements on this product's channel (the last complete list), 0 = none. Kept while
        /// the list is stale, so a lost 0xF6 doesn't hand control back.</summary>
        public ushort ChannelDDI(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts ? cChannelDDI[ProductID] : (ushort)0;
        }

        /// <summary>The rate DDI a product with nothing on it is announced with, so the TC's VT offers it to outputs of that
        /// type; its units follow the output once one is on it (No_Layout_No_Assign_Design.md § 7 Q6).</summary>
        public ushort OfferedDDI(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts ? cOfferedDDI[ProductID] : (ushort)0;
        }

        // an empty product keeps its stored type while a connected output has that type; the others go to the types with the
        // fewest empty products. A type without one takes the highest empty product of a type that has more than one. With no
        // outputs connected: the stored types.
        private ushort[] OfferTypes(List<clsImplementList.ImplementElement> Elements, ushort[] Channel)
        {
            ushort[] Result = new ushort[RateProducts];
            List<ushort> Types = Elements.Select(E => E.DDI).Distinct().OrderBy(D => D).ToList();
            List<int> Empty = Enumerable.Range(0, RateProducts).Where(i => Channel[i] == 0).ToList();
            foreach (int i in Empty)
            {
                ushort Stored = Core.Products.Item(i).TCddi();
                if (Types.Count == 0 || Types.Contains(Stored)) Result[i] = Stored;
            }
            if (Types.Count > 0)
            {
                foreach (int i in Empty.Where(p => Result[p] == 0))
                {
                    Result[i] = Types.OrderBy(T => Empty.Count(p => Result[p] == T)).First();
                }
                foreach (ushort Type in Types.Where(T => !Empty.Any(p => Result[p] == T)))
                {
                    int Spare = Empty.Where(p => Empty.Count(q => Result[q] == Result[p]) > 1).DefaultIfEmpty(-1).Max();
                    if (Spare >= 0) Result[Spare] = Type;
                }
            }
            return Result;
        }

        // the connected outputs on a product, in list order
        private List<clsImplementList.ImplementElement> OnProductNow(int ProductID, List<clsImplementList.ImplementElement> Elements)
        {
            return Elements.Where(E => E.Mode == clsImplementList.AssignMode.Source && E.Source == ProductID + 1).ToList();
        }

        /// <summary>The product's note for the run screen's name line (Products_Sections_Modules_Design.md § 7 item 4): the
        /// first of its outputs, with others on the product, that isn't applying ("Boom R disabled", "Boom R not in
        /// use": refused or no reply); with every output disabled on its VT, "Disabled on VT". "" when none. Changes are
        /// logged to the PGN log, with every such output.</summary>
        public string OutputNote(int ProductID)
        {
            string Result = "";
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                List<clsImplementList.ImplementElement> Elements = List.Elements();
                var On = OnProductNow(ProductID, Elements);
                List<string> Notes = new List<string>();
                if (On.Count > 0 && On.All(E => E.Disabled))
                {
                    Notes.Add("Disabled on VT");
                }
                else if (On.Count > 1)
                {
                    foreach (var E in On)
                    {
                        string Note = NoteFor(E, On);
                        if (Note != "") Notes.Add(Note);
                    }
                }
                if (Notes.Count > 0) Result = Notes[0];

                string All = string.Join("; ", Notes);
                if (All != cNotes[ProductID])
                {
                    cNotes[ProductID] = All;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + (All == "" ? " all modules in use" : " " + All));
                }
            }
            return Result;
        }

        // one output's note, with others on its product (On): disabled on its VT (158 = 3) or Rx state refused (AOG-TC
        // RxState 3: refused, turned 158 off, or no reply). Alone on its product: "Disabled on VT", or the Rx cases.
        private static string NoteFor(clsImplementList.ImplementElement E, List<clsImplementList.ImplementElement> On)
        {
            string Result = "";
            const byte RxRefused = 3;
            if (E.Disabled || E.RxState == RxRefused)
            {
                // short, for the run screen's name line: the output only, with its module when the product has several
                bool OneModule = On.All(El => El.Name == E.Name);
                Result = (OneModule ? OutputLabel(E) : ModuleLabel(E)) + (E.Disabled ? " disabled" : " not in use");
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
                    FirstSeen.Clear();
                }

                // elements on each product now (an operator's Auto on the product it resolves to); the channel also counts
                // one the TC drives from it on Auto by itself, so it gets VR off until placed (§ 4, test 15)
                ushort[] Own = new ushort[RateProducts];
                ushort[] Channel = new ushort[RateProducts];
                List<string>[] OnProduct = new List<string>[RateProducts];
                for (int i = 0; i < RateProducts; i++) OnProduct[i] = new List<string>();
                foreach (var E in Elements)
                {
                    int Product = ProductOf(E);
                    if (Product >= 0)
                    {
                        if (Own[Product] == 0) Own[Product] = E.DDI;
                        OnProduct[Product].Add(E.Key);
                    }
                }
                foreach (var E in Elements)
                {
                    int Driven = DrivenOn(E);
                    if (Driven >= 0 && Channel[Driven] == 0) Channel[Driven] = Own[Driven] != 0 ? Own[Driven] : E.DDI;
                }
                cOwnDDI = Own;
                cChannelDDI = Channel;
                cOfferedDDI = OfferTypes(Elements, Channel);

                if (Fresh)
                {
                    PlaceNewElements(Elements, OnProduct);
                    EnableUsed(Elements, OnProduct);
                    FindReconfigured(Elements);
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

        // a product is changed while its outputs don't match its record (No_Layout_No_Assign_Design.md § 4): an output on it,
        // or driven by it, isn't in the record (another implement, element or rate type; also the first output on a product
        // with no record), or one in the record is gone from the list while its implement is on it (the DDOP changed). Worked
        // out on every list, so a change undone before the check goes away by itself. No Rx request while changed
        // (clsProduct.VariableRate, the global VR stays as it is).
        private void FindReconfigured(List<clsImplementList.ImplementElement> Elements)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                bool Changed = Elements.Any(E => DrivenOn(E) == i && !Identities[i].Contains(E.Key))
                    || Identities[i].Any(K => !Elements.Any(E => E.Key == K) && ModuleConnected(K, Elements));
                if (Changed != cReconfigured[i])
                {
                    cReconfigured[i] = Changed;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (i + 1).ToString()
                        + (Changed ? " outputs changed, no Rx until checked" : " outputs match its record again"));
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

        // "Module: output" (Products_Sections_Modules_Design.md § 1)
        private static string ModuleLabel(clsImplementList.ImplementElement E)
        {
            string Module = E.ImplementName != "" ? E.ImplementName : "Module " + E.ImplementNumber.ToString();
            return Module + ": " + OutputLabel(E);
        }

        private static string OutputLabel(clsImplementList.ImplementElement E)
        {
            return E.Designator != "" ? E.Designator : "Output " + E.Element.ToString();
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

        // the product an element is on, or, on Auto, the one the TC drives it from now; -1 = none. A chosen source counts
        // before it drives (the list can show it first), so RC never sends its rate to an output nobody has checked.
        private int DrivenOn(clsImplementList.ImplementElement E)
        {
            int Result = ProductOf(E);
            if (Result < 0 && E.Resolved >= 1 && E.Resolved <= RateProducts) Result = E.Resolved - 1;
            return Result;
        }

        // an element seen with a source or None that is now Auto: set outside RC (RC never sends Auto), left on Auto. Also one
        // on Auto that the TC drives from the product whose record holds it: it was on Auto when the operator checked the
        // product or was set to Auto since, and RC has restarted (§ 7 Q2). Also one saved as the operator's Auto: with several
        // products of its type the TC matches it to none, so the record can't tell.
        private void TrackOperatorAuto(List<clsImplementList.ImplementElement> Elements)
        {
            foreach (var E in Elements)
            {
                if (E.Mode == clsImplementList.AssignMode.Auto)
                {
                    bool SetNow = LastMode.TryGetValue(E.Key, out var Was) && Was != clsImplementList.AssignMode.Auto;
                    bool OnRecord = E.Resolved >= 1 && E.Resolved <= RateProducts && Identities[E.Resolved - 1].Contains(E.Key);
                    bool Saved = SavedAuto.Contains(E.Key);
                    if ((SetNow || OnRecord || Saved) && OperatorAuto.Add(E.Key))
                    {
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: " + Label(E)
                            + (SetNow ? " set to Auto outside RC, left on Auto"
                                : (OnRecord ? " on Auto on its own product, left on Auto" : " set to Auto earlier, left on Auto")));
                        SaveAuto(E.Key, true);
                    }
                }
                else
                {
                    OperatorAuto.Remove(E.Key);
                    SaveAuto(E.Key, false);     // a source or None chosen since
                }
                LastMode[E.Key] = E.Mode;
                if (!FirstSeen.ContainsKey(E.Key)) FirstSeen[E.Key] = DateTime.Now;
            }
            foreach (string Key in LastMode.Keys.ToList())
            {
                if (!Elements.Any(E => E.Key == Key))
                {
                    LastMode.Remove(Key);
                    OperatorAuto.Remove(Key);
                    FirstSeen.Remove(Key);
                }
            }
        }

        // on Auto with no product yet, but on a record: after a start AOG-TC may not have matched it to RC's products yet, so
        // it can still be the operator's Auto (TrackOperatorAuto). Not placed until AutoWaitMs after it came on the list.
        private bool AwaitingMatch(clsImplementList.ImplementElement E, DateTime Now)
        {
            return E.Mode == clsImplementList.AssignMode.Auto && E.Resolved == 0 && !OperatorAuto.Contains(E.Key)
                && Identities.Any(L => L.Contains(E.Key))
                && FirstSeen.TryGetValue(E.Key, out DateTime Seen) && (Now - Seen).TotalMilliseconds < AutoWaitMs;
        }

        // an output nobody has assigned (Auto, not the operator's) goes on a product (0xF7 Source), in this order, the
        // lowest product within a step (No_Layout_No_Assign_Design.md § 2.1); RC never groups:
        //  1. its record holds the output (back where it was; with others only when they are all on the record too)
        //  2. its record holds the same module and element with another rate type, gone from the list
        //  3. no record   4. any (its record is of an implement that is away)
        // 2-4 only a product with nothing on it. Not its record: FindReconfigured marks it changed. None left: None.
        private void PlaceNewElements(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            DateTime Now = DateTime.Now;
            int Implements = Elements.Select(E => E.Name).Distinct().Count();

            foreach (var E in Elements)
            {
                if (E.Mode == clsImplementList.AssignMode.Auto && !OperatorAuto.Contains(E.Key) && !E.Applying && !AwaitingMatch(E, Now)
                    && (!Asked.TryGetValue(E.Key, out var Last) || (Now - Last.Time).TotalMilliseconds >= AskAgainMs))
                {
                    int Target = -1;
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Identities[i].Contains(E.Key) && OnProduct[i].Concat(PendingKeys(i, E.Key, Now)).All(K => Identities[i].Contains(K))) Target = i;
                    }

                    bool[] Empty = new bool[RateProducts];
                    for (int i = 0; i < RateProducts; i++)
                    {
                        // one on Auto that is applying can't be moved off the product driving it: taken too; also a
                        // product whose own output is still awaiting its match
                        Empty[i] = OnProduct[i].Count == 0 && PendingKeys(i, E.Key, Now).Count == 0
                            && !Elements.Any(X => X.Key != E.Key && X.Applying && DrivenOn(X) == i)
                            && !Elements.Any(X => X.Key != E.Key && Identities[i].Contains(X.Key) && AwaitingMatch(X, Now));
                    }

                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Empty[i] && Identities[i].Any(K => ParseKey(K, out ulong N, out ushort El, out _) && N == E.Name && El == E.Element
                            && !Elements.Any(X => X.Key == K))) Target = i;
                    }

                    bool Free = false;      // set up from the implement: name and units
                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Empty[i] && Identities[i].Count == 0)
                        {
                            Target = i;
                            Free = true;
                        }
                    }

                    for (int i = 0; i < RateProducts && Target < 0; i++)
                    {
                        if (Empty[i])
                        {
                            Target = i;
                            Free = Core.Products.Item(i).TCddi() != E.DDI;      // another rate type: its own units mean nothing here
                        }
                    }

                    if (Target >= 0)
                    {
                        SetSource(E, clsImplementList.AssignMode.Source, (byte)(Target + 1));
                        Asked[E.Key] = (Now, Target);
                        SetUp(Target, E, Free, Implements);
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

        // other elements just given to a product, whose Source hasn't shown in the list yet
        private List<string> PendingKeys(int Product, string Key, DateTime Now)
        {
            return Asked.Where(A => A.Key != Key && A.Value.Product == Product && (Now - A.Value.Time).TotalMilliseconds < AskAgainMs)
                .Select(A => A.Key).ToList();
        }

        // the VT can put an output on a product RC has never used (every product with a rate type is announced,
        // clsTaskControllerRate.InfoDDI): enabled, or nothing would be sent for it (Enabled is greyed in ISOBUS mode)
        private void EnableUsed(List<clsImplementList.ImplementElement> Elements, List<string>[] OnProduct)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                if (OnProduct[i].Count > 0 && !Core.Products.Item(i).Enabled)
                {
                    SetUp(i, Elements.First(E => E.Key == OnProduct[i][0]), false, Elements.Select(E => E.Name).Distinct().Count());
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (i + 1).ToString() + " enabled, an output was put on it");
                }
            }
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

        // a product's units changed: the map is metric (Map_Units_Design.md), so its rates stay the same and only show in the
        // new unit. Tank, applied and the job's readings are converted. A change of type (volume / mass / count) converts
        // nothing: tank and applied keep their numbers, and the map isn't used for the product (the product is marked
        // changed, § 10 e, for the operator to set them).
        private static void ApplyUnits(int ProductID, byte Coverage, QuantityUnits Unit)
        {
            clsProduct Prd = Core.Products.Item(ProductID);
            UnitIsSet(ProductID);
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
                    RateMap.MapController.RateCollector?.ScaleProduct(ProductID, Old / New, Prd.RateUnitText());   // the job's readings held now
                }

                // the tank and the quantities applied: the same amounts in the new unit (Units_Plan.md § 11)
                double QuantityScale = (OldQuantity > 0 && NewQuantity > 0) ? OldQuantity / NewQuantity : 1;
                bool QuantityChanged = Math.Abs(QuantityScale - 1) > 1e-9;
                if (QuantityChanged) Prd.ScaleQuantities(QuantityScale);

                string Now = Prd.RateUnitText();
                Props.WriteActivityLog("ISOBUS product " + (ProductID + 1).ToString() + " units " + Was + " -> " + Now
                    + (!SameType ? ", type changed: tank and applied not converted"
                        : (QuantityChanged ? ", tank and applied x " + QuantityScale.ToString("G6") : "")));
                Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (ProductID + 1).ToString() + " units " + Was + " -> " + Now);
                RateMap.MapController.UnitsChanged();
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
                if (cOwnDDI[i] != 0)
                {
                    Channels++;
                    if (!ActualsMatched(i) || HasDvp(i)) AllWithoutDvp = false;
                    if (!AnyDvp && UnitsFromDvp(i, cOwnDDI[i], out byte DvpCoverage, out _))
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
                if (cOwnDDI[i] != 0)
                {
                    clsProduct Prd = Core.Products.Item(i);
                    if (ActualsMatched(i))
                    {
                        bool Follow = true;
                        if (!UnitsFromDvp(i, cOwnDDI[i], out byte Coverage, out QuantityUnits Unit))
                        {
                            if (!HasDvp(i))
                            {
                                UnitsFromVt(Prd, cOwnDDI[i], false, out Coverage, out Unit);
                            }
                            else
                            {
                                Follow = false;
                                LogUnknownDvp(i);
                            }
                        }
                        if (Follow) UnitIsSet(i);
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
                        + " fits no unit of DDI " + cOwnDDI[ProductID].ToString() + ", units kept");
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
                if (cOwnDDI[i] != 0 && ActualsMatched(i))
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

        private void SaveAuto(string Key, bool On)
        {
            if (On ? SavedAuto.Add(Key) : SavedAuto.Remove(Key)) Props.SetProp(AutoKey, string.Join(";", SavedAuto));
        }

        private static string Label(clsImplementList.ImplementElement E)
        {
            return (E.ImplementName != "" ? E.ImplementName : "Implement " + E.ImplementNumber.ToString()) + " / " + E.Designator
                + " (DDI " + E.DDI.ToString() + ")";
        }
    }
}
