using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace Kobalt.TakeControl.Control
{
    /// <summary>
    /// What the game builds on the screen for one aircraft when the local player gets into it
    /// (<c>Aircraft.SetupLocalPlayerAndUI</c>, <c>Cockpit.Cockpit_OnAircraftInitialize</c>). The game builds it once
    /// and removes it only with the aircraft, so for a player who changes seats it is put away and taken out again:
    /// nothing is built twice, and the damage picture is kept. It still goes away with its aircraft, by the game's hand.
    /// </summary>
    internal sealed class CockpitHud
    {
        private static readonly Dictionary<Aircraft, CockpitHud> Known = new Dictionary<Aircraft, CockpitHud>();

        private static readonly AccessTools.FieldRef<Aircraft, StatusDisplay> StatusDisplayOf =
            AccessTools.FieldRefAccess<Aircraft, StatusDisplay>("statusDisplay");
        private static readonly AccessTools.FieldRef<HUDAppManager, Aircraft> AppsAircraft =
            AccessTools.FieldRefAccess<HUDAppManager, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<Cockpit, TacScreen> TacScreenOf =
            AccessTools.FieldRefAccess<Cockpit, TacScreen>("tacScreen");
        private static readonly System.Reflection.MethodInfo BuildTacScreen =
            AccessTools.Method(typeof(Cockpit), "Cockpit_OnAircraftInitialize");

        // Inactive: whatever is under it stays hidden, even if the game switches the object itself on.
        private static GameObject _storage;

        private readonly Aircraft _aircraft;
        private readonly Dictionary<Transform, Transform> _homes = new Dictionary<Transform, Transform>();
        private HUDAppManager _apps;
        private PhysicalHUDAppManager _physicalApps;
        private bool _built;

        private CockpitHud(Aircraft aircraft)
        {
            _aircraft = aircraft;
        }

        public static CockpitHud For(Aircraft aircraft)
        {
            foreach (Aircraft gone in new List<Aircraft>(Known.Keys))
            {
                if (gone == null)
                {
                    Known.Remove(gone);
                }
            }

            if (!Known.TryGetValue(aircraft, out CockpitHud hud))
            {
                hud = new CockpitHud(aircraft);
                Known.Add(aircraft, hud);
            }

            return hud;
        }

        /// <summary>The aircraft must already be the one on <see cref="CombatHUD"/>, with its target camera set up.</summary>
        public void Show()
        {
            if (_built)
            {
                TakeOut();
            }
            else
            {
                Build();
            }

            ShowTacScreen();
        }

        public void PutAway()
        {
            if (!_built)
            {
                Adopt();
            }

            if (_storage == null)
            {
                _storage = new GameObject("KTC_StoredCockpitHud");
                _storage.SetActive(false);
            }

            foreach (Transform item in _homes.Keys)
            {
                if (item != null)
                {
                    item.SetParent(_storage.transform, worldPositionStays: false);
                }
            }

            TacScreen screen = FindTacScreen(out _);
            if (screen != null)
            {
                screen.gameObject.SetActive(false);
            }
        }

        // The player's own aircraft: the game has built everything already.
        private void Adopt()
        {
            _built = true;
            Remember(StatusDisplayOf(_aircraft));

            HUDAppManager apps = SceneSingleton<HUDAppManager>.i;
            if (apps != null && AppsAircraft(apps) == _aircraft)
            {
                _apps = apps;
                Remember(apps);
            }

            PhysicalHUDAppManager physical = SceneSingleton<PhysicalHUDAppManager>.i;
            if (physical != null && physical.Aircraft == _aircraft)
            {
                _physicalApps = physical;
                Remember(physical);
            }
        }

        // The same steps as Aircraft.SetupLocalPlayerAndUI.
        private void Build()
        {
            _built = true;
            AircraftParameters parameters = _aircraft.GetAircraftParameters();
            StatusDisplay status = Object.Instantiate(parameters.StatusDisplay, Vector3.zero, Quaternion.identity).GetComponent<StatusDisplay>();

            if (parameters.HUDExtras != null)
            {
                GameObject extras = Object.Instantiate(parameters.HUDExtras, SceneSingleton<FlightHud>.i.GetHUDCenter());
                _apps = extras.GetComponentInChildren<HUDAppManager>(includeInactive: true);
                Remember(extras.transform);
            }

            GameObject physicalPrefab = parameters.physicalHUDExtras;
            if (physicalPrefab == null && !string.IsNullOrEmpty(parameters.aircraftName))
            {
                string name = parameters.aircraftName + "_PhysicalHUDExtras";
                physicalPrefab = Resources.Load<GameObject>(name);
                if (physicalPrefab == null)
                {
                    physicalPrefab = Resources.Load<GameObject>("PhysicalHUDExtras/" + name);
                }
            }

            PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
            if (physicalPrefab != null && root != null)
            {
                GameObject extras = Object.Instantiate(physicalPrefab, root.HUDCenter);
                extras.transform.localPosition = Vector3.zero;
                extras.transform.localRotation = Quaternion.identity;
                Remember(extras.transform);
                _physicalApps = extras.GetComponent<PhysicalHUDAppManager>();
                if (_physicalApps != null)
                {
                    _physicalApps.Initialize(_aircraft);
                }
            }

            StatusDisplayOf(_aircraft) = status;
            status.Initialize(_aircraft);
            Remember(status);
        }

        private void TakeOut()
        {
            foreach (KeyValuePair<Transform, Transform> item in _homes)
            {
                if (item.Key != null && item.Value != null)
                {
                    item.Key.SetParent(item.Value, worldPositionStays: false);
                }
            }

            // The game finds both through their singletons, which now point to the other aircraft's.
            if (_physicalApps != null)
            {
                SceneSingleton<PhysicalHUDAppManager>.i = _physicalApps;
            }

            if (_apps != null)
            {
                SceneSingleton<HUDAppManager>.i = _apps;
                _apps.EvaluateGranularFallback();
            }
        }

        private void Remember(Component item)
        {
            if (item != null)
            {
                _homes[item.transform] = item.transform.parent;
            }
        }

        private void ShowTacScreen()
        {
            TacScreen screen = FindTacScreen(out Cockpit cockpit);
            if (screen != null)
            {
                screen.gameObject.SetActive(true);
            }
            else if (cockpit != null)
            {
                BuildTacScreen.Invoke(cockpit, null);
            }
        }

        private TacScreen FindTacScreen(out Cockpit cockpit)
        {
            cockpit = _aircraft.cockpit != null ? _aircraft.cockpit.GetComponentInChildren<Cockpit>(includeInactive: true) : null;
            return cockpit != null ? TacScreenOf(cockpit) : null;
        }
    }
}
