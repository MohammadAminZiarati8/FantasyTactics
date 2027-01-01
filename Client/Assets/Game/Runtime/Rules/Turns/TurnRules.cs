using System;
using System.Collections.Generic;

namespace Game.Rules
{
    public sealed class TurnRules
    {
        public int ActionLimit { get; }
        public BattleTime WaitingCost { get; }
        public bool ConfirmWait { get; }
        public BattleTime EnemyWaitingCap { get; }
        public BattleTime ExchangeCost { get; }
        public int ExchangeActions { get; }
        public int MaxExchanges { get; }
        public int MaxCardsPerExchange { get; }

        public TurnRules(int actionLimit = 2, int waitingCost = 3, bool confirmWait = true, int enemyWaitingCap = 3,
            int exchangeCost = 3, int exchangeActions = 0, int maxExchanges = 1, int maxCardsPerExchange = 1)
        {
            if (actionLimit <= 0) throw new ArgumentOutOfRangeException(nameof(actionLimit));
            if (waitingCost <= 0) throw new ArgumentOutOfRangeException(nameof(waitingCost));
            if (enemyWaitingCap <= 0) throw new ArgumentOutOfRangeException(nameof(enemyWaitingCap));
            if (exchangeCost < 0) throw new ArgumentOutOfRangeException(nameof(exchangeCost));
            if (exchangeActions < 0) throw new ArgumentOutOfRangeException(nameof(exchangeActions));
            if (maxExchanges < 0) throw new ArgumentOutOfRangeException(nameof(maxExchanges));
            if (maxCardsPerExchange <= 0) throw new ArgumentOutOfRangeException(nameof(maxCardsPerExchange));
            ActionLimit = actionLimit;
            WaitingCost = new BattleTime(waitingCost);
            ConfirmWait = confirmWait;
            EnemyWaitingCap = new BattleTime(enemyWaitingCap);
            ExchangeCost = new BattleTime(exchangeCost);
            ExchangeActions = exchangeActions;
            MaxExchanges = maxExchanges;
            MaxCardsPerExchange = maxCardsPerExchange;
        }

        // Decision 170. The caller establishes the absence of legal options, including basic movement.
        public BattleTime ForcedWaitCost(BattleTime now, IEnumerable<BattleTime> cooldownEnds)
        {
            if (cooldownEnds == null) throw new ArgumentNullException(nameof(cooldownEnds));
            var delay = EnemyWaitingCap;
            foreach (var end in cooldownEnds)
            {
                var remaining = now.RemainingUntil(end);
                if (!remaining.Equals(BattleTime.Zero) && remaining.CompareTo(delay) < 0)
                    delay = remaining;
            }
            return delay;
        }
    }
}
