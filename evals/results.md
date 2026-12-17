# Agent eval results — 2026-12-17 23:40 UTC

Each case ran 3 times. A run passes when the answer is valid, the action is one of the
accepted ones, a credit has the exact amount, and the tool budget held. Unflagged bills pass when
the agent does not run.

| Case | Bill | Accepted | Actions per run | Passed | Avg tools | Avg tokens in/out | Avg ms |
|---|---|---|---|---|---|---|---|
| Water spike, suspected leak (unit 102) | 180 | hold | hold, hold, hold | 3/3 | 4.0 | 5779 / 586 | 4293 |
| Duplicate paid twice, first copy (unit 201) | 181 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 2.7 | 3735 / 463 | 3009 |
| Duplicate paid twice, second copy (unit 201) | 193 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 3.0 | 4706 / 459 | 3248 |
| Vacant unit, minimum electricity tariff (unit 22) | 191 | release | release, release, release | 3/3 | 4.7 | 6354 / 625 | 4416 |
| Vacant unit, minimum water tariff (unit 22) | 192 | release | release, release, release | 3/3 | 3.7 | 3986 / 555 | 4036 |
| Regular bill matching a fee's amount (unit 202) | 183 | release | hold ✗, hold ✗, hold ✗ | 0/3 | 4.0 | 7280 / 608 | 4706 |
| Reconnection fee, same amount, own invoice (unit 202) | 194 | release / hold | hold, hold, hold | 3/3 | 3.7 | 4904 / 586 | 3781 |
| Unpaid duplicate, original copy (unit 12) | 188 | release / hold | hold, invalid  ✗, hold | 2/3 | 3.7 | 5359 / 501 | 3819 |
| Unpaid duplicate, second copy (unit 12) | 195 | hold | hold, invalid credit ✗, hold | 2/3 | 3.0 | 4228 / 434 | 3159 |
| Normal bill, not flagged (unit 202 water) | 184 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |
| Building-wide +20% electricity, not flagged (unit 21) | 189 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |

**Total: 24/29 runs passed.** Tokens: 138994 in, 14455 out.
