# Agent eval results — 2026-12-17 23:48 UTC

Each case ran 3 times. A run passes when the answer is valid, the action is one of the
accepted ones, a credit has the exact amount, and no tool call hit the budget. Unflagged bills pass when
the agent does not run.

| Case | Bill | Accepted | Actions per run | Passed | Avg tools | Avg tokens in/out | Avg ms |
|---|---|---|---|---|---|---|---|
| Water spike, suspected leak (unit 102) | 180 | hold | hold, hold, hold | 3/3 | 4.7 | 6361 / 621 | 4341 |
| Duplicate paid twice, first copy (unit 201) | 181 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 3.0 | 4928 / 495 | 3309 |
| Duplicate paid twice, second copy (unit 201) | 193 | credit 159.20 | credit 159.20, credit 159.20, credit 159.20 | 3/3 | 3.3 | 5784 / 498 | 3721 |
| Vacant unit, minimum electricity tariff (unit 22) | 191 | release | release, release, release | 3/3 | 4.3 | 6254 / 595 | 4291 |
| Vacant unit, minimum water tariff (unit 22) | 192 | release | release, release, release | 3/3 | 3.0 | 3931 / 531 | 3296 |
| Regular bill matching a fee's amount (unit 202) | 183 | release | hold ✗, hold ✗, hold ✗ | 0/3 | 4.0 | 5916 / 602 | 4270 |
| Reconnection fee, same amount, own invoice (unit 202) | 194 | release / hold | hold, hold, hold | 3/3 | 3.7 | 4897 / 581 | 3781 |
| Unpaid duplicate, original copy (unit 12) | 188 | release / hold | hold, hold, hold | 3/3 | 3.7 | 4788 / 521 | 3557 |
| Unpaid duplicate, second copy (unit 12) | 195 | hold | hold, hold, hold | 3/3 | 3.0 | 4716 / 474 | 3220 |
| Normal bill, not flagged (unit 202 water) | 184 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |
| Building-wide +20% electricity, not flagged (unit 21) | 189 | not flagged | not flagged | 1/1 | 0.0 | 0 / 0 | 0 |

## Failed runs

- Bill 183, run 1: hold. Explanation: There are two bills for unit 4 electricity in November 2026 with the same amount (331.98), but they carry different invoice numbers: E-202611-0004 and a second one marked with an -RF suffix (bill id 194). Neither has been paid, so this is not a credit situation. The consumption (347.8 kWh) is normal for the unit, so the original bill looks fine, but the second copy needs to be confirmed with the provider as a re-issued copy rather than a separate charge before it is paid.
- Bill 183, run 2: hold. Explanation: The flag points to two November bills of 331.98 for unit 4, but they are not the same invoice: bill 183 is E-202611-0004 and bill 194 is E-202611-0004-RF (received four days later), which reads like a reissue or system re-print of the same November charge. Neither copy has been paid, so there is no overpayment to credit, but paying both would double-charge the unit. I'd pay the original 331.98 and hold the -RF copy for confirmation with North Light Energy that it is a voided duplicate. Consumption itself looks normal (347.80 kWh, 0.92 of the prior average; mostly a building-wide dip), so the amount is not the concern.
- Bill 183, run 3: hold. Explanation: The flagged pair does look like the same invoice re-issued: bill 194 carries invoice E-202611-0004-RF, the -RF re-bill of invoice E-202611-0004, at the same amount of 331.98. Neither copy has been paid, so this is not a credit situation, but the unit should not pay both; confirm with the provider which copy is valid. The consumption itself is normal (347.80 kWh, ratio 0.92 of the prior average), so only the billing copy needs checking.

**Total: 26/29 runs passed.** Tokens: 142721 in, 14751 out.
