using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    [Serializable]
    public sealed class MapDefinition
    {
        public string Id;
        public string DisplayName;
        public List<TaskDefinition> Tasks = new List<TaskDefinition>();
        public List<SecretMissionDefinition> SecretMissions = new List<SecretMissionDefinition>();
        public List<string> CrewPersonalChallenges = new List<string>();
    }

    /// <summary>
    /// First-priority map (master prompt section 16). Pure data: the Unity scene supplies the
    /// trigger volumes that report each step. Task chain:
    /// gather -> chop -> cook -> serve (gated behind meeting 1), with clean_station in parallel
    /// so a body that is waiting on the stove still has something to do.
    /// </summary>
    public static class KitchenCatastrophe
    {
        public const string MapId = "kitchen_catastrophe";

        public static MapDefinition Create()
        {
            var map = new MapDefinition { Id = MapId, DisplayName = "Kitchen Catastrophe" };

            map.Tasks.Add(new TaskDefinition
            {
                Id = "gather_ingredients",
                Description = "Collect a carrot, a tomato and an onion into the prep bowl (any order).",
                Steps = new[] { "First ingredient in the prep bowl", "Second ingredient in the prep bowl", "Third ingredient in the prep bowl" },
                CheckpointAfterSteps = new[] { 0, 1, 2 },
                RequiredObjects = new[] { "carrot", "tomato", "onion", "prep_bowl" },
                Interactions = InteractionType.Grab | InteractionType.Carry | InteractionType.Navigate,
                SabotageTags = new[] { "ingredient", "tomato" },
                FailureConditions = "Ingredient leaves the bowl before chopping or falls out of bounds.",
                RecoveryConditions = "Fallen ingredients respawn in the pantry crate after the recovery delay.",
                Difficulty = 1,
            });
            map.Tasks.Add(new TaskDefinition
            {
                Id = "chop_vegetables",
                Description = "Carry the bowl to the board, hold the vegetables steady with one hand and chop with the other.",
                Prerequisites = new[] { "gather_ingredients" },
                Steps = new[] { "Bowl on chopping board", "Vegetables held steady", "Vegetables chopped" },
                CheckpointAfterSteps = new[] { 0 },
                RequiredObjects = new[] { "prep_bowl", "knife", "chopping_board" },
                Interactions = InteractionType.Grab | InteractionType.TwoHanded | InteractionType.Operate,
                SabotageTags = new[] { "knife", "ingredient" },
                FailureConditions = "Knife or vegetables dropped mid-chop.",
                RecoveryConditions = "Knife returns to the block; vegetables stay on the board.",
                Difficulty = 2,
            });
            map.Tasks.Add(new TaskDefinition
            {
                Id = "cook_soup",
                Description = "Tip the vegetables into the pot, set the stove dial (the Head reads the recipe card) and stir.",
                Prerequisites = new[] { "chop_vegetables" },
                Steps = new[] { "Vegetables in pot", "Stove dial set to recipe", "Soup stirred" },
                CheckpointAfterSteps = new[] { 1 },
                RequiredObjects = new[] { "soup_pot", "stove", "recipe_card", "ladle" },
                Interactions = InteractionType.Operate | InteractionType.Inspect | InteractionType.Balance,
                SabotageTags = new[] { "soup_pot" },
                FailureConditions = "Pot knocked off the stove.",
                RecoveryConditions = "A refilled pot slides out of the dumbwaiter after the recovery delay.",
                RecoverySeconds = 5f,
                Difficulty = 2,
            });
            map.Tasks.Add(new TaskDefinition
            {
                Id = "serve_customer",
                Description = "Ladle soup into the bowl and carry it two-handed to the impatient customer.",
                Prerequisites = new[] { "cook_soup" },
                Steps = new[] { "Soup ladled into bowl", "Bowl carried to the service hatch", "Bowl placed in front of the right customer" },
                CheckpointAfterSteps = Array.Empty<int>(), // a spilled or broken bowl must be re-filled
                RequiredObjects = new[] { "soup_bowl", "ladle", "customer_counter" },
                Interactions = InteractionType.TwoHanded | InteractionType.Carry | InteractionType.Navigate | InteractionType.Balance,
                RequiresMeetingSlotsPassed = 1, // the finale always happens after the first meeting
                SabotageTags = new[] { "soup_bowl", "fragile" },
                FailureConditions = "Bowl dropped or delivered to the wrong customer.",
                RecoveryConditions = "A clean bowl appears on the shelf; re-ladle from the pot.",
                Difficulty = 3,
            });
            map.Tasks.Add(new TaskDefinition
            {
                Id = "clean_station",
                Description = "Grab the sponge, wipe the greasy counter and put the sponge back.",
                Steps = new[] { "Sponge grabbed", "Counter wiped", "Sponge returned" },
                CheckpointAfterSteps = new[] { 1 },
                RequiredObjects = new[] { "sponge", "greasy_counter" },
                Interactions = InteractionType.Grab | InteractionType.Operate | InteractionType.Navigate,
                SabotageTags = new[] { "sponge" },
                Difficulty = 1,
            });

            map.SecretMissions.Add(new SecretMissionDefinition
            {
                Id = "drop_tomato", MapId = MapId, Description = "Make a hand drop the tomato.",
                ActivatesWithTask = "gather_ingredients", ExpiresWhenTaskCompleted = "chop_vegetables",
                RequiredEvent = PhysicalEventKind.ObjectReleased, RequiredObjectTag = "tomato",
            });
            map.SecretMissions.Add(new SecretMissionDefinition
            {
                Id = "fumble_knife", MapId = MapId, Description = "Make a hand fumble the knife during chopping.",
                ActivatesWithTask = "chop_vegetables", ExpiresWhenTaskCompleted = "chop_vegetables",
                RequiredEvent = PhysicalEventKind.ObjectReleased, RequiredObjectTag = "knife",
            });
            map.SecretMissions.Add(new SecretMissionDefinition
            {
                Id = "spill_pot", MapId = MapId, Description = "Knock the soup pot off the stove.",
                ActivatesWithTask = "cook_soup", ExpiresWhenTaskCompleted = "serve_customer",
                RequiredEvent = PhysicalEventKind.ObjectSpilled, RequiredObjectTag = "soup_pot",
            });
            map.SecretMissions.Add(new SecretMissionDefinition
            {
                Id = "drop_soup_bowl", MapId = MapId, Description = "Release the finished soup bowl before it reaches the customer.",
                ActivatesWithTask = "serve_customer", ExpiresWhenTaskCompleted = "serve_customer",
                RequiredEvent = PhysicalEventKind.ObjectReleased, RequiredObjectTag = "soup_bowl",
            });
            map.SecretMissions.Add(new SecretMissionDefinition
            {
                Id = "wrong_customer", MapId = MapId, Description = "Deliver the soup to the wrong customer.",
                ActivatesWithTask = "serve_customer", ExpiresWhenTaskCompleted = "serve_customer",
                RequiredEvent = PhysicalEventKind.WrongDelivery, RequiredObjectTag = "soup_bowl",
            });

            map.CrewPersonalChallenges.Add("Assist three successful task steps.");
            map.CrewPersonalChallenges.Add("Help the body get back up after a fall.");
            map.CrewPersonalChallenges.Add("Operate the stove dial.");
            return map;
        }
    }
}
