
using BraindanceExpansion;

internal static class ActorCounterChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var upper = new[]
        {
            new PrimaryDefinition("food","Food",false,0,250,0,0,0),
            new PrimaryDefinition("dream","Dream",false,0,150,0,0,0),
            new PrimaryDefinition("racing","Racing",false,0,250,0,0,0),
        };
        var dark = new[]
        {
            new PrimaryDefinition("assault","Assault",true,3,1500,0,0,0),
            new PrimaryDefinition("smuggling","Smuggling",true,2,1000,0,0,0),
            new PrimaryDefinition("theft","Theft",true,2,750,0,0,0),
        };
        check(ActorCounterRules.PickupEligible(true,true,false) &&
              !ActorCounterRules.PickupEligible(true,true,true) &&
              !ActorCounterRules.PickupEligible(true,false,false) &&
              !ActorCounterRules.PickupEligible(false,true,false),
            "outer counter, dragging and unowned transfers do not count as receiving the free master");
        foreach(ActorTier tier in Enum.GetValues<ActorTier>())
        {
            var choices = tier==ActorTier.Dark?dark:upper;
            var initial = ActorContract.Start(Guid.NewGuid(),tier,7,-1,10000,true,true,false,
                choices.Select(t=>new ActorOption(t.Id,t.FixedBase)).ToArray(),2)!;
            var paid = initial.Choose(0,8,10000,true,new[]{"clear-audio"})!;
            var before = paid.Encode();
            var presented = paid.BuildDelivery(9,choices[0],3,false)!;
            check(paid.State == ActorContractState.AwaitingDelivery && paid.Encode()==before &&
                ActorCounterRules.IsContractMaster(presented,paid.Id) &&
                !ActorCounterRules.IsContractMaster(Tape.Raw(Guid.NewGuid(),3),paid.Id),
                "presenting or failed placement does not finish the order; only the paid physical ID matches: "+tier);
            var reloaded=ActorContract.Read(before,id=>choices.FirstOrDefault(row=>row.Id==id))!;
            var recovered = reloaded.BuildDelivery(12,choices[0],3,false)!;
            check(recovered.Instance==presented.Instance && recovered.Content.PrimaryTheme==presented.Content.PrimaryTheme &&
                  recovered.Content.ExtraContent.SequenceEqual(presented.Content.ExtraContent) && reloaded.PortraitKey==paid.PortraitKey,
                "after an unclaimed outside counter clears, saved contract reconstructs same paid master: "+tier);
            var hauled = reloaded.MarkDelivered(ActorCounterRules.PickupEligible(true,true,false));
            check(hauled.State==ActorContractState.Delivered && hauled.BuildDelivery(12,choices[0],3,false)==null &&
                reloaded.MarkDelivered(ActorCounterRules.PickupEligible(true,true,true)).State==ActorContractState.AwaitingDelivery,
                "only owned pickup ends the paid contract and prevents another delivery: "+tier);
        }
    }
}
