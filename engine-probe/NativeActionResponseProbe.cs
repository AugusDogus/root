using System.Text.Json;
using Canis.utils.ids;
using dwd.core.match.selection;
using Networking.selection.messages;
using Networking.selection.messages.outgoing;
using Networking.selection.targetinformation;
using Networking.selection.targetresponse;

namespace RootEngineProbe;

// Exercise the complete response built by Root, including targets it omits.
internal static class NativeActionResponseProbe
{
    public static void Run(List<object> results, List<string> failures)
    {
        var source = new EntityID(Guid.NewGuid().ToString());
        var target = new EntityID(Guid.NewGuid().ToString());
        var writerObject = new UnityEngine.GameObject("Native action response test");
        try
        {
            var writer = writerObject.AddComponent<tuber.client.match.canis.TuberCanisMatch>();
            var factory = new SelectionNodeFactory();
            factory.OverrideSessionWriter(writer.Cast<dwd.core.session.ISessionWriter>());
            CheckMovementCancel(factory, results, failures);
            for (var mask = 0; mask < 8; mask++)
            {
                var information = Enumerable.Range(0, 3).Select(index => (TargetInformation)new EntityListTargetInformation
                {
                    Selected = (mask & (1 << index)) != 0, ValidTargets = new[] { target },
                    NumberToSelect = 1, MinimumToSelect = 1, Forced = true
                }).ToArray();
                var offer = new SelectionWithTargetsRequired { SourceID = source };
                offer.TargetMap.Add(source, information);
                var node = new SelectionWithTargetsNode(offer, factory.Cast<ISelectionNodeFactory>());
                node.Select(source);
                node.Current = node.Cast<ISelectionNode>();
                var next = node.NodeToAdvanceTo();
                for (var index = 0; next is not null && index < information.Length; index++)
                {
                    var child = next.Cast<EntityListTargetNode>();
                    child.Select(target);
                    node.Current = next;
                    next = child.NodeToAdvanceTo();
                }
                if (next is not null) throw new InvalidOperationException("Native target chain did not terminate.");
                var response = node.getResponseMessage(false).Cast<SelectionWithTargets>();
                var choices = response.selection.targetResponses.Select(item =>
                    (TargetChoice)new TargetChoice.Entities(item.Cast<EntityListTargetResponse>().EntityList
                        .Select(id => id.ToString()).ToArray())).ToArray();
                var actual = TargetChoice.ValidateResponse(information, choices);
                if (actual != ChoiceResult.Accepted)
                    failures.Add($"Native action response mask={mask}, targets={choices.Length}: {actual}");
                if (TargetChoice.ValidateResponse(information, choices.Append(new TargetChoice.Entities(Array.Empty<string>())).ToArray()) == ChoiceResult.Accepted)
                    failures.Add($"Action accepted an extra target response: mask={mask}");
                if (choices.Length > 0 && TargetChoice.ValidateResponse(information, choices.Skip(1).ToArray()) == ChoiceResult.Accepted)
                    failures.Add($"Action accepted a missing player-selected target: mask={mask}");
                results.Add(new { kind = "native-action-response", mask, targets = choices.Length, ours = actual.ToString() });
            }
        }
        finally { UnityEngine.Object.Destroy(writerObject); }
    }

    private static void CheckMovementCancel(SelectionNodeFactory factory, List<object> results, List<string> failures)
    {
        // A real MovePieces.SelectDestination prompt identifies an ability as
        // its source, but keys the optional destination by the chosen clearing.
        var ability = new EntityID(Guid.NewGuid().ToString());
        var clearing = new EntityID(Guid.NewGuid().ToString());
        var destination = new EntityID(Guid.NewGuid().ToString());
        var offer = new SelectionWithTargetsRequired { SourceID = ability, IgnoreFirst = true, Forced = false };
        var information = new TargetInformation[] { new EntityListTargetInformation
        {
            Selected = true, ValidTargets = new[] { destination },
            NumberToSelect = 1, MinimumToSelect = 1, Forced = false
        } };
        offer.TargetMap.Add(clearing, information);
        var node = new SelectionWithTargetsNode(offer, factory.Cast<ISelectionNodeFactory>());
        node.Select(clearing);
        node.Current = node.Cast<ISelectionNode>();
        var next = node.NodeToAdvanceTo() ?? throw new InvalidOperationException("Missing destination node.");
        node.Current = next;
        var response = node.getResponseMessage(true).Cast<SelectionWithTargets>();
        JsonElement sent = default;
        var client = new PrivateClient("test-token", request =>
        {
            sent = JsonSerializer.SerializeToElement(request);
            return Task.FromResult(JsonSerializer.SerializeToElement(new { ok = true }));
        });
        try
        {
            PrivateClient.SendChoice(response);
            client.Update(0);
            // Passing would drop the selected clearing. Root sends an explicit
            // empty destination list, even with a minimum of one on the offer.
            var accepted = node.MayCancel && client.Notice is null &&
                sent.ValueKind == JsonValueKind.Object && sent.GetProperty("op").GetString() == "targets" &&
                sent.GetProperty("counter").GetInt32() == response.counter &&
                sent.GetProperty("source").GetString() == clearing.ToString() &&
                TargetChoice.TryParse(sent.GetProperty("targets"), out var choices) &&
                choices.Length == 1 && choices[0] is TargetChoice.Entities { Values.Length: 0 } &&
                TargetChoice.ValidateResponse(information, choices) == ChoiceResult.Accepted;
            if (!accepted) failures.Add("Movement cancellation did not reach the host as an empty destination for the chosen clearing.");
            results.Add(new { kind = "movement-cancel", accepted });
        }
        finally { client.Stop(); }
    }
}
