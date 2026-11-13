"""Recalcul indépendant des cas dorés de CalcGoldenTests.cs (formules seules, sans le code C#).
Usage : python golden_recalc.py. Calcul manuel, non vérifié contre une publication.
Repris du script du relecteur (artifacts/review-p7-calc/recalc.py) puis complété après la revue P7."""
from math import sqrt

r0 = 0.01851; r1 = 1.25 * r0          # cuivre, guide UTE C 15-105
a0 = 0.02941; a1 = 1.25 * a0          # aluminium
lam = 0.08e-3                          # Ω/m
CMAX, CMIN = 1.10, 0.95                # défauts après revue (M3)
Un = 400


def p(name, *v):
    print(name, *("%.6f" % x for x in v))


def drop(b, rho, L, S, cos, I):
    u = b * (rho * L / S * cos + lam * L * sqrt(1 - cos * cos)) * I
    return u, 100 * u / 230


p("G20", *drop(2, r1, 30, 2.5, 1.0, 16))
p("G22", *drop(1, r1, 100, 35, 0.85, 100))
p("G50 cos=1", *drop(1, r1, 200, 240, 1.0, 350))
p("G50 cos=0.8", *drop(1, r1, 200, 240, 0.8, 350))
p("G51 Al", *drop(2, a1, 50, 16, 0.9, 40))

# Source amont (réseau 500 MVA + transformateur 630 kVA 4 % 6 500 W)
zq = Un**2 / 500e6; xq = .995 * zq; rq = .1 * xq
sn = 630e3; zt = .04 * Un**2 / sn; rt = 6500 * Un**2 / sn**2; xt = sqrt(zt**2 - rt**2)
R = rq + rt; X = xq + xt
z = sqrt(R * R + X * X)
ik3 = CMAX * Un / (sqrt(3) * z); ik2 = CMIN * Un / (2 * z); ik1 = CMIN * Un / sqrt(3) / z
p("G24 R X ik3 ik2 ik1 ikmin", R * 1e3, X * 1e3, ik3, ik2, ik1, min(ik2, ik1))
p("G24 ik3 avec c=1,05", 1.05 * Un / (sqrt(3) * z))

# G25 : + 50 m Cu 95 mm², retour 50 mm²
Rm = R + r0 * 50 / 95; Xm = X + lam * 50
Rl = R + r1 * 50 * (1 / 95 + 1 / 50); Xl = X + 2 * lam * 50
Rn = R + r1 * 50 / 95
ik1 = CMIN * Un / sqrt(3) / sqrt(Rl**2 + Xl**2); ik2 = CMIN * Un / 2 / sqrt(Rn**2 + Xm**2)
p("G25 ik3 ik1 ik2 ikmin", CMAX * Un / sqrt(3) / sqrt(Rm**2 + Xm**2), ik1, ik2, min(ik1, ik2))

# M1 : + 10 m Cu 240/240
Rn = R + r1 * 10 / 240; Xn = X + lam * 10
Rl = R + r1 * 10 * (2 / 240); Xl = X + 2 * lam * 10
ik2 = CMIN * Un / 2 / sqrt(Rn**2 + Xn**2); ik1 = CMIN * Un / sqrt(3) / sqrt(Rl**2 + Xl**2)
p("G24b 240mm2 ik2 ik1 ikmin", ik2, ik1, min(ik1, ik2))

# G27 : réseau seul + 20 m Cu 2,5/2,5
R, X = rq, xq
p("G27 ik3 ik2 ik1",
  CMAX * Un / sqrt(3) / sqrt((R + r0 * 20 / 2.5)**2 + (X + lam * 20)**2),
  CMIN * Un / 2 / sqrt((R + r1 * 20 / 2.5)**2 + (X + lam * 20)**2),
  CMIN * Un / sqrt(3) / sqrt((R + r1 * 20 * .8)**2 + (X + lam * 40)**2))

p("G28", 0.8 * 230 / (r1 * 50 * 0.8))
p("G29", 184 / (1.15 * r1 * 100 * (1 / 150 + 1 / 95)))
p("G37", 0.8 * 230 * 2.5 / (r1 * 2 * 160))
p("G39", 0.8 * 230 * 16 / (r1 * 2.6 * 160))
p("G40", 0.8 * 230 * 150 / (1.15 * r1 * (1 + 150 / 95) * 2000))
p("G41", 0.8 * 230 * sqrt(3) * 4 / (2 * r1 * 2 * 200), 0.8 * 230 * 4 / (2 * r1 * 2 * 200))
# M4 : Sph 4, SPE 4, Sn 10 ; S1 = min(Sn, Sph) = 4 ; boucle réelle (relecteur) 1/4 + 1/10 + 2/4
p("G52 Lmax S1=min / S1=Sn (ancien) / boucle réelle",
  0.8 * 230 * 4 / (2 * r1 * 2 * 200), 0.8 * 230 * 10 / (2 * r1 * (1 + 10 / 4) * 200), 184 / (r1 * 0.85 * 200))
p("G53 Al TN 16/16 Ia 160", 0.8 * 230 * 16 / (a1 * 2 * 160))
p("G30 G31", sqrt(3000**2 * .2) / 115, (143 * 16 / 5000)**2, (115 * 2.5 / 3000)**2)
