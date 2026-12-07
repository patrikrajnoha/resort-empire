using System;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    [CreateAssetMenu(menuName = "Resort Empire/UI/Character Message Catalog", fileName = "CharacterMessages")]
    public sealed class CharacterMessageCatalog : ScriptableObject
    {
        [SerializeField] private Sender[] senders;

        [Serializable]
        private sealed class Sender
        {
            public string name;
            public Sprite portrait;
            public Color avatarBackground = Color.white;
            public Message[] messages;
        }

        [Serializable]
        private sealed class Message
        {
            [TextArea(2, 4)] public string text;
            public Condition condition;
            public bool idleOnly;
        }

        internal enum Condition { Any, NewResort, Returning, AllWavesComplete }

        internal readonly struct Selection
        {
            public Selection(string sender, Sprite portrait, Color avatarBackground, string text, Condition condition)
            {
                Sender = sender;
                Portrait = portrait;
                AvatarBackground = avatarBackground;
                Text = text;
                this.condition = condition;
            }

            private readonly Condition condition;
            public string Sender { get; }
            public Sprite Portrait { get; }
            public Color AvatarBackground { get; }
            public string Text { get; }
            public bool IsValid => Text != null;
            public bool Fits(MainMenuSaveSummary save) => Matches(condition, save);
        }

        internal Selection Pick(MainMenuSaveSummary save, Selection previous, float idleWeight, System.Random random)
        {
            if (senders == null) return default;

            var selection = default(Selection);
            var sameSender = default(Selection);
            var totalWeight = 0f;
            var sameSenderWeight = 0f;
            foreach (var sender in senders)
            {
                if (sender?.messages == null || string.IsNullOrWhiteSpace(sender.name)) continue;
                foreach (var message in sender.messages)
                {
                    if (message == null || string.IsNullOrWhiteSpace(message.text)
                        || message.text == previous.Text || !Matches(message.condition, save)) continue;

                    var weight = message.idleOnly ? idleWeight : 1f;
                    if (weight <= 0f) continue;

                    // Weighted reservoir sampling keeps the last sender as a fallback for small catalogs.
                    if (sender.name == previous.Sender)
                    {
                        sameSenderWeight += weight;
                        if (random.NextDouble() * sameSenderWeight < weight)
                            sameSender = Select(sender, message);
                    }
                    else
                    {
                        totalWeight += weight;
                        if (random.NextDouble() * totalWeight < weight)
                            selection = Select(sender, message);
                    }
                }
            }

            return selection.IsValid ? selection : sameSender;
        }

        private static Selection Select(Sender sender, Message message) =>
            new Selection(sender.name, sender.portrait, sender.avatarBackground, message.text, message.condition);

        private static bool Matches(Condition condition, MainMenuSaveSummary save) => condition switch
        {
            Condition.Any => true,
            Condition.NewResort => save?.ContinueState == MainMenuContinueState.NoSave,
            Condition.Returning => save?.CanContinue == true,
            Condition.AllWavesComplete => save?.AllWavesComplete == true,
            _ => false
        };
    }
}
