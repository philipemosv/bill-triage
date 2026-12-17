# Agent eval results — 2026-12-17 23:53 UTC

Each case ran 3 times. A run passes when the answer is valid, the action is one of the
accepted ones, a credit has the exact amount, and no tool call hit the budget. Unflagged bills pass when
the agent does not run.

| Case | Bill | Accepted | Actions per run | Passed | Avg tools | Avg tokens in/out | Avg ms |
|---|---|---|---|---|---|---|---|
| Water spike, suspected leak (unit 102) | 180 | hold | hold, hold, hold | 3/3 | 4.0 | 6093 / 538 | 4699 |
| Duplicate paid twice, first copy (unit 201) | 181 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 3.0 | 5781 / 503 | 3510 |
| Duplicate paid twice, second copy (unit 201) | 193 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 3.3 | 5070 / 480 | 3341 |
| Vacant unit, minimum electricity tariff (unit 22) | 191 | release | release, release, release | 3/3 | 4.3 | 6337 / 600 | 4582 |
| Vacant unit, minimum water tariff (unit 22) | 192 | release | release, release, release | 3/3 | 3.3 | 4118 / 515 | 3303 |
| Regular bill matching a fee's amount (unit 202) | 183 | release | hold ✗, release, hold ✗ | 1/3 | 4.0 | 4950 / 548 | 3757 |
| Reconnection fee, same amount, own invoice (unit 202) | 194 | release / hold | hold, hold, hold | 3/3 | 3.3 | 4777 / 520 | 3949 |
| Unpaid duplicate, original copy (unit 12) | 188 | release / hold | hold, hold, hold | 3/3 | 4.7 | 7093 / 576 | 4819 |
| Unpaid duplicate, second copy (unit 12) | 195 | hold | hold, hold, hold | 3/3 | 3.7 | 5058 / 497 | 3449 |
| Normal bill, not flagged (unit 202 water) | 184 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |
| Building-wide +20% electricity, not flagged (unit 21) | 189 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |

## Failed runs

- Bill 183, run 1: hold. Explanation: Bill 183 was flagged as a possible duplicate because bill 194 in the same month has the same amount. The two invoice numbers are different (E-202611-0004 and E-202611-0004-RF), so the flag alone doesn't settle it, but the "-RF" suffix on the second bill implies a reissue of the same invoice rather than a separate charge. Since neither copy has any payment recorded, the far safer course is to hold payment and confirm with North Light Energy which invoice is authoritative before paying; this is not a credit case because no money has been paid twice.
- Bill 183, run 3: hold. Explanation: Bill 183 and bill 194 cover the same month with the same amount, but bill 194 carries a different invoice number (E-202611-0004-RF), suggesting a re-issued or corrected copy rather than a true duplicate. Neither bill has been paid, so paying both would overcharge the unit. Hold bill 183 until the provider confirms which invoice is valid and cancels the other; the consumption (347.80 kWh, 0.92× the 6-month average) is otherwise in line with history, so the bill itself looks legitimate once the copy question is resolved.

**Total: 27/29 runs passed.** Tokens: 147831 in, 14333 out.
