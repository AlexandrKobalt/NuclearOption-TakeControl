using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Rewired;
using Rewired.Data;
using Rewired.Data.Mapping;

namespace Kobalt.TakeControl.Input
{
    /// <summary>
    /// The mod's own entry in the game's control settings, next to the flight controls. The game stores what the
    /// player binds to it, and gives it the default key in control layouts saved before the mod was installed.
    /// </summary>
    internal static class SwitchAction
    {
        // Saved layouts refer to the action by this number: never change it.
        private const int ActionId = 71407;
        private const string ActionName = "KobaltTakeControl";
        private const string Title = "Take / Give Control";

        private const KeyboardKeyCode DefaultKey = KeyboardKeyCode.F7;

        // Rewired's number of the F7 key; its own lookup is not public.
        private const int DefaultKeyElement = 104;

        // A button of the game among the flight controls: the new one is made like it and goes to the same list.
        private const string Neighbour = "Eject";

        private static readonly AccessTools.FieldRef<UserData, List<InputAction>> ActionsOf =
            AccessTools.FieldRefAccess<UserData, List<InputAction>>("actions");
        private static readonly AccessTools.FieldRef<UserData, ActionCategoryMap> CategoriesOf =
            AccessTools.FieldRefAccess<UserData, ActionCategoryMap>("actionCategoryMap");
        private static readonly AccessTools.FieldRef<UserData, List<ControllerMap_Editor>> KeyboardMapsOf =
            AccessTools.FieldRefAccess<UserData, List<ControllerMap_Editor>>("keyboardMaps");

        /// <summary>Not while a menu is open: there the key may be pressed to bind it.</summary>
        public static bool IsPressed
        {
            get
            {
                return ReInput.isReady && GameManager.playerInput != null && GameManager.flightControlsEnabled
                    && !GameplayUI.GameIsPaused
                    && GameManager.playerInput.GetButtonDown(ActionId);
            }
        }

        /// <summary>What the player has bound to it, null if nothing.</summary>
        public static string KeyName
        {
            get
            {
                ActionElementMap map = GameManager.playerInput?.controllers.maps.GetFirstElementMapWithAction(ActionId, skipDisabledMaps: false);
                return map?.elementIdentifierName;
            }
        }

        /// <summary>Must run before Rewired reads its settings.</summary>
        public static void Register(UserData settings)
        {
            List<InputAction> actions = ActionsOf(settings);
            if (actions.Exists(action => action.id == ActionId))
            {
                return;
            }

            InputAction neighbour = actions.Find(action => action.name == Neighbour);
            if (neighbour == null)
            {
                Plugin.Log.LogError($"No '{Neighbour}' among the game's controls: the mod has no key. The game may have changed.");
                return;
            }

            actions.Add(MakeLike(neighbour));
            CategoriesOf(settings).AddAction(neighbour.categoryId, ActionId);

            ControllerMap_Editor keyboard = KeyboardMapsOf(settings).Find(map => map.actionElementMaps.Exists(element => element.actionId == neighbour.id));
            if (keyboard == null)
            {
                Plugin.Log.LogWarning("No default key: bind one in the control settings.");
                return;
            }

            // Field by field: the constructor that takes a key looks it up in Rewired, which has not started yet.
            var key = new ActionElementMap();
            SetField(key, "_actionId", ActionId);
            SetField(key, "_elementType", ControllerElementType.Button);
            SetField(key, "_axisContribution", Pole.Positive);
            SetField(key, "_keyboardKeyCode", DefaultKey);
            SetField(key, "_actionCategoryId", neighbour.categoryId);
            SetField(key, "_elementIdentifierId", DefaultKeyElement);
            keyboard.actionElementMaps.Add(key);
            Plugin.Log.LogInfo($"'{Title}' added to the control settings.");
        }

        // Takes over the settings of the neighbour's kind; the texts, also the keys of their translations, are its own.
        private static InputAction MakeLike(InputAction neighbour)
        {
            var action = (InputAction)Activator.CreateInstance(typeof(InputAction), nonPublic: true);
            SetField(action, "_id", ActionId);
            SetField(action, "_name", ActionName);
            SetField(action, "_descriptiveName", Title);
            SetField(action, "_type", InputActionType.Button);
            SetField(action, "_behaviorId", neighbour.behaviorId);
            SetField(action, "_categoryId", neighbour.categoryId);
            SetField(action, "_userAssignable", true);
            return action;
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = AccessTools.Field(target.GetType(), name) ?? throw new MissingFieldException(target.GetType().Name, name);
            field.SetValue(target, value);
        }
    }
}
