using tuber.client.prompt;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// A prompter can host many successive dialogs. Cache the components, including
// inactive ones, but always read their live state. Root also loads additive
// scenes and creates prompts before their first activation.
internal sealed class NativeModalScopes
{
    private int sceneCount;
    private int activeScene;
    private int refreshAfter;
    private TuberPrompter[] presenters = Array.Empty<TuberPrompter>();

    public void Invalidate() => refreshAfter = 0;

    public bool Covered(TuberModalScope minimum)
    {
        var scene = SceneManager.GetActiveScene().handle;
        if (sceneCount != SceneManager.sceneCount || activeScene != scene || Time.frameCount >= refreshAfter)
        {
            presenters = Object.FindObjectsOfType<TuberPrompter>(true).ToArray();
            sceneCount = SceneManager.sceneCount;
            activeScene = scene;
            refreshAfter = Time.frameCount + 90;
        }
        foreach (var presenter in presenters)
        {
            if (presenter == null) { Invalidate(); continue; }
            if (!presenter.gameObject.activeInHierarchy || !presenter.IsPrompting) continue;
            var scopes = presenter.GetScopes();
            for (var i = 0; i < scopes.Count; i++)
                if (scopes[i] >= minimum) return true;
        }
        return false;
    }
}
