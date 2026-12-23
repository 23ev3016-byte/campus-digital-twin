// NetPlayer.cs - one visitor's character on the network.
// The visitor who owns it (State Authority) moves it with the mouse; everyone else just sees it move
// (NetworkTransform syncs the position) and sees the name above it.

using Fusion;
using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NameTag))]
public class NetPlayer : NetworkBehaviour
{
    [Networked, OnChangedRender(nameof(OnNameChanged))]
    public NetworkString<_32> PlayerName { get; set; }

    public override void Spawned()
    {
        var move = GetComponent<PlayerClickMove>();
        var agent = GetComponent<NavMeshAgent>();

        if (HasStateAuthority)
        {
            // This is ME: take my name, enable mouse movement, and let the camera follow me.
            PlayerName = PlayerSession.Name;
            if (agent != null) agent.enabled = true;
            if (move != null) move.enabled = true;
            var cam = FindAnyObjectByType<OrbitCamera>();
            if (cam != null) cam.target = transform;
            gameObject.name = "Me (" + PlayerSession.Name + ")";
        }
        else
        {
            // Someone else: their PC moves it, we only display it.
            if (move != null) move.enabled = false;
            if (agent != null) agent.enabled = false;
        }
        OnNameChanged();
    }

    void OnNameChanged()
    {
        string n = PlayerName.ToString();
        GetComponent<NameTag>().SetName(n);
        if (!HasStateAuthority && n.Length > 0) gameObject.name = "Visitor (" + n + ")";
    }
}
