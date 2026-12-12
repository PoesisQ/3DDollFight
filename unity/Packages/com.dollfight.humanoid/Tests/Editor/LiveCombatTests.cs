using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveCombatTests
    {
        [Test]
        public void IceCrystalVisualLoadsAsATexturedMeshWithTheLongAxisUp()
        {
            var crystal = Resources.Load<GameObject>("DollFight/IceCrystal");
            Assert.That(crystal, Is.Not.Null);
            var filter = crystal.GetComponentInChildren<MeshFilter>();
            Assert.That(filter, Is.Not.Null);
            var size = filter.sharedMesh.bounds.size;
            Assert.That(size.y, Is.GreaterThan(Mathf.Max(size.x, size.z)));
            Assert.That(filter.GetComponent<MeshRenderer>().sharedMaterial.mainTexture, Is.Not.Null);
            Assert.That(Resources.Load<Shader>("DollFight/Shaders/IceCrystal"), Is.Not.Null);
        }

        [Test]
        public void ContinuousWavesKeepOneSecondCadencePerPlayer()
        {
            var combat = new LiveCombat(null, null);
            Assert.That(combat.TrySubmitContinuousWave(0, Vector3.up, 2 * Vector3.right, .25f), Is.True);
            Assert.That(combat.TrySubmitContinuousWave(0, Vector3.up, Vector3.right, 1.24f), Is.False);
            Assert.That(combat.TrySubmitContinuousWave(1, Vector3.up, Vector3.left, .5f), Is.True);
            Assert.That(combat.TrySubmitContinuousWave(0, Vector3.up, Vector3.right, 1.25f), Is.True);
            Assert.That(combat.Waves.Count, Is.EqualTo(3));
            Assert.That(combat.Waves[0].Position, Is.EqualTo(Vector3.up + .2f * Vector3.right));
            Assert.That(combat.Waves[1].Position, Is.EqualTo(Vector3.up + .2f * Vector3.left));
        }

        LiveCombat combat;
        LiveCombatFrame[] pose;
        float criticalRoll;
        int criticalRolls;

        [SetUp]
        public void SetUp()
        {
            criticalRoll = .99f;
            criticalRolls = 0;
            combat = CreateCombat();
            pose = new[] { Body(0), Body(2) };
            Hand(0, 0, -1); Hand(0, 1, -1);
            Hand(1, 0, 3); Hand(1, 1, 3);
        }

        LiveCombat CreateCombat(LiveCombatProfile p0 = null, LiveCombatProfile p1 = null)
        {
            return new LiveCombat(p0, p1, () => { criticalRolls++; return criticalRoll; });
        }

        static LiveCombatFrame Body(float x)
        {
            var frame = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) frame.visible[i] = false;
            frame.bones[0] = new Vector3(x, .75f, 0);
            frame.bones[2] = new Vector3(x, 1.25f, 0);
            frame.bones[4] = new Vector3(x, 1.85f, 0);
            frame.visible[0] = frame.visible[2] = frame.visible[4] = true;
            return frame;
        }

        void Hand(int player, int side, float x, float y = 1, float z = 0)
        {
            int wrist = 7 + side * 3;
            Vector3 direction = player == 0 ? Vector3.right : Vector3.left;
            pose[player].bones[wrist] = new Vector3(x, y, z) - direction * .03f;
            pose[player].bones[wrist - 1] = pose[player].bones[wrist] - direction * .24f;
            pose[player].visible[wrist] = pose[player].visible[wrist - 1] = true;
        }

        void Tick(float time, bool legs = true) => combat.Step(time, pose[0], pose[1], legs);
        LiveCombatEvent One()
        {
            combat.FlushContacts();
            Assert.That(combat.Events.Count, Is.EqualTo(1));
            return combat.Events[0];
        }

        [Test]
        public void FacingShieldReturnsWaveToSenderAndCreditsDefender()
        {
            pose[1].palmCenter[0] = new Vector3(1.55f, 1, 0);
            pose[1].shieldNormal[0] = Vector3.left;
            combat.SubmitWave(0, new Vector3(.35f, 1, 0), Vector3.right, .10f, 0);
            Tick(0);
            Tick(.40f);
            Assert.That(One().contact.outcome, Is.EqualTo("reflect"));
            Assert.That(combat.Waves[0].Owner, Is.EqualTo(1));
            Assert.That(combat.Waves[0].Velocity.x, Is.LessThan(0));
            Tick(.95f);
            var hit = One();
            Assert.That(hit.contact.attacker, Is.EqualTo(1));
            Assert.That(hit.sourceMove, Is.EqualTo(LiveMove.EnergyWave));
            Assert.That(hit.effectiveHit, Is.True);
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(91));
            Assert.That(combat.Fighters[1].MatchStats.TotalDamage, Is.EqualTo(9));
            Assert.That(combat.Fighters[1].MatchStats.PunchHits, Is.Zero);
            Assert.That(combat.Waves, Is.Empty);
        }

        [Test]
        public void CantedShieldPreservesSpeedAndSendsTheShotOffAxis()
        {
            Vector3 normal = new Vector3(-1, .6f, .8f).normalized;
            pose[1].palmCenter[1] = new Vector3(1.55f, 1, 0);
            pose[1].shieldNormal[1] = normal;
            combat.SubmitWave(0, new Vector3(.3f, 1, 0), Vector3.right, .09f, 0);
            Tick(0);
            Vector3 expected = Vector3.Reflect(combat.Waves[0].Velocity, normal);
            Tick(.55f);
            Assert.That(One().contact.outcome, Is.EqualTo("reflect"));
            Assert.That(Vector3.Distance(combat.Waves[0].Velocity, expected), Is.LessThan(.0001f));
            Tick(2.6f);
            Assert.That(combat.Waves, Is.Empty);
            Assert.That(combat.Fighters[0].hp + combat.Fighters[1].hp, Is.EqualTo(200));
        }

        [TestCase(0f, 1f)]
        [TestCase(.65f, -1f)]
        public void BackOfShieldOrShotOutsideDiscCanReachTorso(float offset, float sign)
        {
            pose[1].palmCenter[0] = new Vector3(1.55f, 1, offset);
            pose[1].shieldNormal[0] = Vector3.right * sign;
            combat.SubmitWave(0, new Vector3(.35f, 1, 0), Vector3.right, .10f, 0);
            Tick(0);
            Tick(.6f);
            Assert.That(One().contact.outcome, Is.EqualTo("hit"));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(91));
        }

        [Test]
        public void AngledPalmTakesHeavyAlongTheShieldWithoutChip()
        {
            pose[1].shieldNormal[0] = new Vector3(-1, 0, 1).normalized;
            pose[1].palmCenter[0] = new Vector3(1.50f, 1, 0);
            Hand(0, 0, .9f); Tick(0);
            combat.Submit(0, LiveMove.Heavy, 0);
            Hand(0, 0, 2f); Tick(.08f);
            var contact = One();
            Assert.That(contact.contact.outcome, Is.EqualTo("deflect"));
            Assert.That(Mathf.Abs(Vector3.Dot(contact.slide, pose[1].shieldNormal[0])), Is.LessThan(.001f));
            Assert.That(contact.slide.z, Is.GreaterThan(.6f));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(100));
        }

        [Test]
        public void TrackingResetDiscardsAirborneAndScheduledWaves()
        {
            combat.SubmitWave(0, Vector3.up, Vector3.right, .1f, 0);
            Tick(0);
            combat.SubmitWave(1, Vector3.up, Vector3.left, .1f, .1f);
            combat.ResetTracking();
            Tick(1);
            Assert.That(combat.Waves, Is.Empty);
            Assert.That(combat.Events, Is.Empty);
        }

        [TestCase(0f, true)]
        [TestCase(.7f, false)]
        public void EnergyWaveStopsAtMeasuredSurfaceOrPassesBesideIt(float pillarZ, bool blocked)
        {
            var pillar = new GameObject("Stone pillar") { layer = LiveStageCover.Layer };
            try
            {
                pillar.transform.position = new Vector3(1, 1, pillarZ);
                pillar.AddComponent<BoxCollider>().size = new Vector3(.12f, 2, .48f);
                Physics.SyncTransforms();
                combat.Cover = new LiveStageCover(Physics.defaultPhysicsScene);
                int absorbed = 0;
                combat.Cover.WaveAbsorbed += (owner, point) => {
                    Assert.That(owner, Is.Zero);
                    Assert.That(point.x, Is.EqualTo(.94f).Within(.01f));
                    absorbed++;
                };
                Tick(0);
                combat.SubmitWave(0, new Vector3(.4f, 1, 0), Vector3.right, .11f, .01f);
                Tick(.7f);
                combat.FlushContacts();
                Assert.That(combat.Waves, Is.Empty);
                Assert.That(absorbed, Is.EqualTo(blocked ? 1 : 0));
                Assert.That(combat.Fighters[1].hp < combat.Fighters[1].maxHp, Is.EqualTo(!blocked));
                if (blocked) Assert.That(combat.Events, Is.Empty);
            }
            finally { Object.DestroyImmediate(pillar); }
        }

        [Test]
        public void MatchStatsKeepActualDamageAndPunchAttemptsAcrossRounds()
        {
            combat = CreateCombat(p1: new LiveCombatProfile { hp = 8 });
            var stats = combat.Fighters[0].MatchStats;
            Hand(0, 0, 2, 1.85f);
            combat.Submit(0, LiveMove.Jab, 0); Tick(0); One();
            combat.Submit(0, LiveMove.Jab, 1); Tick(.1f); Tick(.4f); // right hand swings wide
            combat.Submit(0, LiveMove.PalmPush, 0); Tick(.5f);
            Assert.That(One().knockout, Is.True);
            Assert.That(stats.TotalDamage, Is.EqualTo(8));
            Assert.That(stats.MaxCombo, Is.EqualTo(2));

            combat.ResetRound(2);
            combat.Submit(0, LiveMove.Heavy, 0); Tick(2);
            Assert.That(One().knockout, Is.True);
            Assert.That(stats.TotalDamage, Is.EqualTo(16));
            Assert.That(combat.Fighters[1].MatchStats.DamageTaken, Is.EqualTo(16));
            Assert.That(stats.Headshots, Is.EqualTo(3));
            Assert.That(stats.MaxCombo, Is.EqualTo(2));
            Assert.That(stats.PunchAttempts, Is.EqualTo(3));
            Assert.That(stats.PunchHits, Is.EqualTo(2));
            Assert.That(stats.PunchAccuracy, Is.EqualTo(2f / 3));
            Assert.That(stats.Title(true), Is.EqualTo("无伤完胜"));
            Assert.That(stats.Title(false), Is.EqualTo("爆头专家"));
            var next = new LiveCombat(null, null).Fighters[0].MatchStats;
            Assert.That(next.TotalDamage, Is.Zero);
            Assert.That(next.PunchAccuracy, Is.Zero);
        }

        [TestCase("{\"parries\":2,\"damageTaken\":1}", "铁壁神挡")]
        [TestCase("{\"perfectDodges\":2}", "闪避大师")]
        [TestCase("{\"punchAttempts\":8,\"punchHits\":2}", "乱拳宗师")]
        public void ReplayStatsDeserializeIntoTheSameTitles(string json, string title)
        {
            Assert.That(JsonUtility.FromJson<DuelMatchStats>(json).Title(false), Is.EqualTo(title));
        }

        [Test]
        public void TwoMovingBodiesCrossBetweenFramesAndSpendOnlyOnce()
        {
            Hand(0, 0, .6f); Tick(0);
            combat.Submit(0, LiveMove.Jab, 0);
            Hand(0, 0, 2.8f);
            for (int i = 0; i < 19; i++) pose[1].bones[i].x -= .5f;
            Tick(.06f);
            var hit = One();
            Assert.That(hit.zone, Is.EqualTo("torso"));
            Assert.That(hit.contact.time, Is.InRange(.001f, .059f));
            Assert.That(hit.contact.damage, Is.EqualTo(5));
            Assert.That(hit.contact.position.x, Is.LessThan(0), "World contact is reflected into the replay HUD's stage space.");
            Tick(.12f);
            Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(95));
        }

        [Test]
        public void SecondContactInTheSameTradeReportsNoDamageAfterKnockout()
        {
            combat = CreateCombat(p1: new LiveCombatProfile { hp = 1 });
            Hand(0, 0, 2);
            Hand(0, 1, 2);
            combat.Submit(0, LiveMove.Jab, 0);
            combat.Submit(0, LiveMove.Jab, 1);
            Tick(0);
            combat.FlushContacts();

            Assert.That(combat.Events.Count, Is.EqualTo(2));
            Assert.That(combat.Events[0].contact.damage, Is.EqualTo(1));
            Assert.That(combat.Events[1].contact.damage, Is.Zero);
        }

        [Test]
        public void EachSettledHitGetsOneIndependentCriticalRollBeforeRoundingDamage()
        {
            Hand(0, 0, 2, 1.85f);
            float[] rolls = { .29999f, .30f, 0f };
            int[] damage = { 13, 9, 11 };
            for (int i = 0; i < rolls.Length; i++)
            {
                criticalRoll = rolls[i];
                combat.Submit(0, LiveMove.Hook, 0);
                Tick(i * .6f);
                var hit = One();
                Assert.That(hit.zone, Is.EqualTo("head"));
                Assert.That(hit.contact.critical, Is.EqualTo(i != 1));
                // 7 x 1.25 to the head; third hit also scales by .85. Round only the final product.
                Assert.That(hit.contact.damage, Is.EqualTo(damage[i]));
                combat.FlushContacts();
                Tick(i * .6f + .1f);
                Assert.That(criticalRolls, Is.EqualTo(i + 1));
            }
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(67));
            Assert.That(combat.Fighters[0].MatchStats.TotalDamage, Is.EqualTo(33));
        }

        [Test]
        public void ParryOnTheOtherPalmWinsOverGuardAndHurtOnTheFirst()
        {
            Hand(0, 0, 2); Hand(1, 0, 2);
            Hand(0, 1, 2, 1, 1); Hand(1, 1, 2, 1, 1);
            pose[1].guardMask = 1; pose[1].parryMask = 2;
            combat = CreateCombat(p1: CharacterCatalog.Load().Get("tripo-b9e9ce29").combatProfile);
            combat.Submit(0, LiveMove.PalmPush, 0);
            Tick(0);
            var parry = One();
            Assert.That(criticalRolls, Is.Zero);
            Assert.That(parry.contact.outcome, Is.EqualTo("parry"));
            Assert.That(combat.Fighters[1].MatchStats.Parries, Is.EqualTo(1));
            Assert.That(combat.Fighters[0].MatchStats.PunchAttempts, Is.Zero);
            Assert.That(parry.guardSide, Is.EqualTo(1));
            Assert.That(parry.knockPlayer, Is.EqualTo(0));
            Assert.That(parry.knockDistance, Is.EqualTo(.25f));
            Assert.That(combat.Fighters[0].staggerUntil, Is.EqualTo(.65f));
            Assert.That(combat.Fighters[1].power, Is.EqualTo(1));
            Assert.That(combat.Fighters[1].buffMultiplier, Is.EqualTo(1.6f).Within(.001f));
            // TRIPO's 1.6x parry counter beats the 1.25x intercept and combines with the head bonus.
            Hand(1, 1, 0, 1.85f); pose[0].windingUp = true;
            Tick(.08f); combat.Submit(1, LiveMove.Jab, 1); Tick(.09f);
            var counter = One().contact;
            Assert.That(counter.counter, Is.True);
            Assert.That(counter.damage, Is.EqualTo(10));
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(90));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void CrossingFistsWithSynchronizedSensorReleasesProduceOneClash(int early)
        {
            Hand(0, 1, .5f); Hand(1, 0, 1.5f); Tick(.02f);
            int late = 1 - early;
            combat.Submit(early, early == 0 ? LiveMove.Heavy : LiveMove.Hook, 1 - early, releaseTime: .021f);
            Tick(.04f);
            combat.Submit(late, late == 0 ? LiveMove.Heavy : LiveMove.Hook, 1 - late, releaseTime: .030f);
            Hand(0, 1, 1.45f); Hand(1, 0, .55f); Tick(.07f);
            var clash = One();
            Assert.That(clash.contact.outcome, Is.EqualTo("clash"));
            Assert.That(clash.contact.time, Is.InRange(.04f, .07f));
            Assert.That(clash.contact.position.x, Is.EqualTo(-1).Within(.05));
            Assert.That(clash.attackSide, Is.EqualTo(1));
            Assert.That(clash.clashSide, Is.Zero);
            Assert.That(clash.knockDistance, Is.GreaterThan(0));
            Assert.That(clash.knockout || clash.effectiveHit, Is.False);
            Assert.That(clash.contact.damage, Is.Zero);
            Assert.That(criticalRolls, Is.Zero);
            foreach (var fighter in combat.Fighters)
            {
                Assert.That(fighter.hp, Is.EqualTo(100));
                Assert.That(fighter.combo, Is.Zero);
                Assert.That(fighter.power, Is.EqualTo(1));
            }
            Hand(0, 1, 2); Hand(1, 0, 0); Tick(.12f);
            combat.FlushContacts(); Assert.That(combat.Events, Is.Empty);
        }

        [TestCase(LiveCombat.TradeWindow, LiveMove.Jab, true)]
        [TestCase(.020f, LiveMove.Heavy, true)]
        [TestCase(.010f, LiveMove.Uppercut, false)]
        [TestCase(.010f, LiveMove.Glancing, true)]
        [TestCase(.010f, LiveMove.PalmPush, true)]
        [TestCase(.010f, LiveMove.Kick, true)]
        public void ClashRequiresTwoVisiblePunchesReleasedInsideTheSameWindow(float delay, LiveMove otherMove, bool visible)
        {
            Hand(0, 0, .9f); Hand(1, 1, 1.1f);
            pose[1].visible[10] = visible;
            combat.Submit(0, LiveMove.Jab, 0, releaseTime: 0);
            combat.Submit(1, otherMove, 1, releaseTime: delay);
            Tick(.025f); combat.FlushContacts();
            Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[0].power + combat.Fighters[1].power, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void SecondHitInAdjacentFrameStillTradesAndCanDoubleKnockOut(int first)
        {
            combat = CreateCombat(new LiveCombatProfile { hp = 5 }, new LiveCombatProfile { hp = 5 });
            int second = 1 - first;
            float firstTarget = 2 * second, secondTarget = 2 * first;
            Hand(first, 0, firstTarget);
            Hand(second, 0, secondTarget + (first == 0 ? .60f : -.60f));
            combat.Submit(first, LiveMove.Jab, 0); combat.Submit(second, LiveMove.Jab, 0);
            Tick(0);
            Assert.That(combat.HasPendingContacts, Is.True);
            Hand(second, 0, secondTarget);
            Tick(.012f);
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(5));
            Tick(.020f);
            Assert.That(combat.Events.Count, Is.EqualTo(2));
            foreach (var evt in combat.Events) Assert.That(evt.knockout && evt.effectiveHit, Is.True);
            Assert.That(combat.Fighters[0].hp + combat.Fighters[1].hp, Is.Zero);
        }

        [Test]
        public void OutsideTradeToleranceAnAlreadySubmittedHeavyBecomesAGlancingContact()
        {
            Hand(0, 0, 2); Hand(1, 0, .80f);
            combat.Submit(0, LiveMove.Jab, 0); combat.Submit(1, LiveMove.Heavy, 0); Tick(0);
            Hand(1, 0, .60f); Tick(.022f);
            Assert.That(One().contact.action, Is.EqualTo("jab"));
            Hand(1, 0, .1f); Tick(.05f);
            var weak = One();
            Assert.That(weak.contact.outcome, Is.EqualTo("glancing"));
            Assert.That(weak.sourceMove, Is.EqualTo(LiveMove.Heavy));
            Assert.That(weak.contact.damage, Is.EqualTo(2));
            Assert.That(weak.contact.comboCount, Is.Zero);
            Assert.That(combat.Fighters[0].staggerUntil, Is.Zero);
            Assert.That(weak.knockDistance, Is.EqualTo(.03f));
        }

        [Test]
        public void ExtendedHandMustActuallyLeaveTheContactBeforeAnotherGlance()
        {
            Hand(0, 0, 2);
            combat.Submit(0, LiveMove.Jab, 0); Tick(0); One();
            combat.Submit(0, LiveMove.Glancing, 0); Hand(0, 0, 1.99f); Tick(.04f);
            combat.FlushContacts(); Assert.That(combat.Events, Is.Empty);
            Hand(0, 0, 1.35f); Tick(.07f);
            Hand(0, 0, 1.95f); Tick(.10f);
            Assert.That(One().contact.outcome, Is.EqualTo("glancing"));
            Tick(.17f); Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(93));
        }

        [Test]
        public void ForcedGlancingPalmKeepsBothPhysicalWeapons()
        {
            Hand(0, 1, 2); // only the right wrist touches
            combat.Submit(0, LiveMove.PalmPush, 0, forceGlancing: true); Tick(0);
            var e = One();
            Assert.That(e.sourceMove, Is.EqualTo(LiveMove.PalmPush));
            Assert.That(e.contact.outcome, Is.EqualTo("glancing"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SuddenDeathAllowsOnlyAnEffectiveHitToFinish(bool blocking)
        {
            combat = CreateCombat(p1: new LiveCombatProfile { hp = 2 });
            Hand(0, 0, 2); Hand(0, 1, 2); Hand(1, 0, 2);
            pose[1].guardMask = blocking ? 1 : 0;
            var attack = blocking ? LiveMove.Heavy : LiveMove.Glancing;
            for (int hand = 0; hand < 2; hand++)
            {
                combat.Submit(0, attack, hand);
                combat.Step(hand * .04f, pose[0], pose[1], suddenDeath: true);
                var chip = One();
                Assert.That(chip.contact.damage, Is.EqualTo(1 - hand));
                Assert.That(chip.knockout || chip.effectiveHit, Is.False);
                Assert.That(combat.Fighters[1].hp, Is.EqualTo(1));
                Assert.That(criticalRolls, Is.Zero);
            }
            pose[1].guardMask = 0;
            combat.Submit(0, LiveMove.Jab, 0);
            combat.Step(.08f, pose[0], pose[1], suddenDeath: true);
            Assert.That(One().knockout, Is.True);
        }

        [Test]
        public void DeskModeSuppressesBothLegCommandsAndRestoringLegsUsesTheFootCapsule()
        {
            // Both foot endpoints miss the torso sphere; the segment through it connects.
            pose[0].visible[13] = pose[0].visible[14] = true;
            pose[0].bones[13] = new Vector3(2, 1, -.5f);
            pose[0].bones[14] = new Vector3(2, 1, .5f);
            combat.Submit(0, LiveMove.Kick, 0); combat.Submit(1, LiveMove.Kick, 1);
            Tick(0, false); combat.FlushContacts();
            Assert.That(combat.Events, Is.Empty);
            combat.Submit(0, LiveMove.Kick, 0); Tick(.04f); var kick = One();
            Assert.That(kick.contact.action, Is.EqualTo("kick"));
            Assert.That(kick.HeavyImpact, Is.True);
            Assert.That(kick.contact.damage, Is.EqualTo(9));
            combat.ResetRound(.05f);
            pose[0].visible[12] = true;
            pose[0].bones[12] = new Vector3(2, 1.85f, 0);
            combat.Submit(0, LiveMove.Kick, 0, knee: true); Tick(.05f);
            var kneeHit = One();
            Assert.That(kneeHit.zone, Is.EqualTo("head"));
            Assert.That(kneeHit.contact.damage, Is.EqualTo(11));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AChamberedKickChangesSurfaceOnlyBeforeItsFirstContact(bool kneeAlreadyHit)
        {
            int starts = 0;
            combat.StrikeStarted += (_, __) => starts++;
            var p = pose[0];
            p.visible[12] = p.visible[13] = true;
            p.bones[12] = new Vector3(kneeAlreadyHit ? 2 : .2f, 1.85f, 0);
            p.bones[13] = new Vector3(2, 1f, 0);
            combat.Submit(0, LiveMove.Kick, 0, knee: true);
            Tick(0);
            combat.FlushContacts();
            int before = combat.Fighters[1].hp;
            Assert.That(before < 100, Is.EqualTo(kneeAlreadyHit));
            combat.ExtendKick(0, 0, .08f);
            Tick(.12f);
            combat.FlushContacts();
            if (kneeAlreadyHit)
                Assert.That(combat.Fighters[1].hp, Is.EqualTo(before));
            else
            {
                Assert.That(combat.Events.Count, Is.EqualTo(1));
                Assert.That(combat.Events[0].contact.time, Is.EqualTo(.08f).Within(.001f));
                Assert.That(combat.Events[0].zone, Is.EqualTo("torso"));
            }
            Assert.That(starts, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ContactCarriesTheDefendersLegSideIndependentlyOfTheStrikingLimb(int side)
        {
            int knee = side == 0 ? 12 : 16;
            pose[1].bones[knee] = new Vector3(2, .48f, 0);
            pose[1].bones[knee + 1] = new Vector3(2, .12f, 0);
            pose[1].visible[knee] = pose[1].visible[knee + 1] = true;
            Hand(0, 1 - side, 2, .22f);
            combat.Submit(0, LiveMove.Jab, 1 - side);
            Tick(0);
            var hit = One();
            Assert.That(hit.zone, Is.EqualTo("leg"));
            Assert.That(hit.legSide, Is.EqualTo(side));
        }

        [Test]
        public void RepeatedGuardStillBlocksAndChargesOnlyFightingSpirit()
        {
            Hand(0, 0, 2); Hand(1, 0, 2); pose[1].guardMask = 1;
            for (int i = 0; i < 9; i++)
            {
                combat.Submit(0, LiveMove.Jab, 0); Tick(i * .6f);
                var blocked = One();
                Assert.That(blocked.contact.outcome, Is.EqualTo("block"));
                Assert.That(blocked.contact.damage, Is.Zero);
            }
            Assert.That(criticalRolls, Is.Zero);
            Assert.That(combat.Fighters[1].power, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(combat.Fighters[1].maxHp));
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void PerfectDodgeRequiresTheStaticCounterfactualAndWaitsForWindowEnd(bool overlap, bool dodge)
        {
            Hand(0, 0, .5f, 1.85f);
            if (!overlap) pose[1].bones[4].z = 1;
            combat.Submit(0, LiveMove.Jab, 0); Tick(0);
            pose[1].bones[4].z = 1; pose[1].dodging = dodge; Tick(.04f);
            Hand(0, 0, 2, 1.85f); Tick(.12f); Tick(.23f);
            Assert.That(combat.Events, Is.Empty); Assert.That(combat.Fighters[1].power, Is.Zero);
            Tick(.26f); combat.FlushContacts();
            Assert.That(criticalRolls, Is.Zero);
            Assert.That(combat.Fighters[1].MatchStats.PerfectDodges, Is.EqualTo(overlap && dodge ? 1 : 0));
            if (!overlap || !dodge) { Assert.That(combat.Events, Is.Empty); return; }
            var evaded = combat.Events[0];
            Assert.That(evaded.contact.outcome, Is.EqualTo("perfect_dodge"));
            Assert.That(evaded.contact.time, Is.EqualTo(.24f).Within(.001));
            Assert.That(combat.Fighters[1].buffMultiplier, Is.EqualTo(1.4f));
            Assert.That(combat.Fighters[1].power, Is.Zero);
            Tick(.28f); Assert.That(combat.Events, Is.Empty);
            Hand(1, 1, 0); Tick(.30f);
            combat.Submit(1, LiveMove.Hook, 1); Tick(.31f);
            var counter = One().contact;
            Assert.That(counter.counter, Is.True);
            Assert.That(counter.damage, Is.EqualTo(10));
        }

        [Test]
        public void DodgingAVisibleChargeBeforeReleaseUsesThatHandsOriginalTarget()
        {
            Hand(0, 0, .4f, 1.85f); pose[0].windupMask = 1; Tick(0);
            pose[1].dodging = true; pose[1].bones[4].z = .9f; Tick(.15f);
            Tick(.28f);
            // The defender is already clear in the immediate previous frame.
            pose[0].windupMask = 0;
            combat.Submit(0, LiveMove.Heavy, 0);
            Hand(0, 0, 2, 1.85f); Tick(.34f); Tick(.60f);
            var dodge = One();
            Assert.That(dodge.contact.outcome, Is.EqualTo("perfect_dodge"));
            Assert.That(dodge.contact.time, Is.EqualTo(.58f).Within(.001));
        }

        [TestCase(LiveMove.PalmPush, false, 4, 3, 3, .45f)]
        [TestCase(LiveMove.PalmPush, true, 4, 4, 4, .45f)]
        [TestCase(LiveMove.Hook, false, 7, 6, 5, .16f)]
        [TestCase(LiveMove.Hook, true, 7, 7, 7, .16f)]
        public void ComboProtectionAndKnockbackFollowTheSelectedProfile(
            LiveMove move, bool mizore, int first, int third, int fourth, float knock)
        {
            combat = CreateCombat(mizore ? CharacterCatalog.Load().Get("mizore").combatProfile : null);
            Hand(0, 0, 2);
            for (int i = 0; i < 4; i++)
            {
                combat.Submit(0, move, 0); Tick(i * .56f);
                var hit = One();
                Assert.That(hit.contact.comboCount, Is.EqualTo(i + 1));
                Assert.That(hit.contact.damage, Is.EqualTo(i < 2 ? first : i == 2 ? third : fourth));
                Assert.That(hit.knockDistance, Is.EqualTo(i < 2 ? knock : knock * 1.6f).Within(.001));
            }
        }

        [TestCase(LiveMove.Jab, 6)]
        [TestCase(LiveMove.Uppercut, 10)]
        public void JabInterceptAndUppercutAgainstCrouchAmplifyTorsoDamage(LiveMove move, int damage)
        {
            Hand(0, 0, 2);
            pose[1].windingUp = move == LiveMove.Jab;
            pose[1].crouching = move == LiveMove.Uppercut;
            combat.Submit(0, move, 0); Tick(0);
            Assert.That(One().contact.damage, Is.EqualTo(damage));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(100 - damage));
        }

        [Test]
        public void ReleaseArmorProtectsFromJabStaggerAndBlockedHeavyChips()
        {
            combat = CreateCombat(p1: new LiveCombatProfile { hp = 115, heavyArmor = true });
            Hand(0, 0, 2); combat.Submit(0, LiveMove.Jab, 0); combat.Submit(1, LiveMove.Heavy, 0); Tick(0); One();
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(110));
            Assert.That(combat.Fighters[1].staggerUntil, Is.Zero);
            combat.ResetRound();
            Hand(0, 1, 0); pose[0].guardMask = 2; Hand(1, 0, 0);
            combat.Submit(1, LiveMove.Heavy, 0); Tick(0);
            Assert.That(One().contact.outcome, Is.EqualTo("block"));
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(98));
        }

        [Test]
        public void EffectiveUltimateIsLimitedPerPlayerForTheWholeMatch()
        {
            ChargeByHitting(0, 0, 6);
            int hpBeforeUltimate = combat.Fighters[1].hp;
            Assert.That(combat.Fighters[0].power, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].power, Is.Zero);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 4), Is.True);
            Assert.That(combat.ResolveSkillContact(false, 4), Is.EqualTo(DuelSkillContact.Hit));
            Assert.That(combat.FinishSkillDamage(4), Is.EqualTo(35));
            Assert.That(combat.FinishSkillDamage(4), Is.Zero);
            Assert.That(criticalRolls, Is.EqualTo(6));
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(hpBeforeUltimate - 35));
            combat.EndSkill(4);

            for (int round = 2; round <= 3; round++)
            {
                float start = 55 * (round - 1);
                combat.ResetRound(start);
                Assert.That(combat.Fighters[0].power, Is.Zero);
                ChargeByHitting(0, start, 5);
                Assert.That(combat.TryStartSkill(0, DuelSkill.Super, start + 3), Is.False);
            }
            ChargeByHitting(1, 114, 5);
            Assert.That(combat.TryStartSkill(1, DuelSkill.Super, 117), Is.True);
            Assert.That(combat.Fighters[1].ultimateUsed, Is.False);
            Assert.That(new LiveCombat(null, null).Fighters[0].ultimateUsed, Is.False);
        }

        [Test]
        public void BlockedUltimateRefundsPowerAndAppliesCooldownWithoutUsingMatchLimit()
        {
            ChargeByHitting(0, 0, 5);
            int hpBeforeUltimate = combat.Fighters[1].hp;
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 3), Is.True);
            Assert.That(combat.ResolveSkillContact(true, 3.1f), Is.EqualTo(DuelSkillContact.Block));
            Assert.That(combat.Fighters[0].power, Is.EqualTo(LiveCombat.FullPower));
            Assert.That(combat.Fighters[0].ultimateUsed, Is.False);
            Assert.That(combat.Fighters[1].power, Is.EqualTo(1));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(hpBeforeUltimate));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 11.09f), Is.False);
            Assert.That(combat.Fighters[0].power, Is.EqualTo(LiveCombat.FullPower));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 11.1f), Is.True);
            combat.EndSkill(11.8f);
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[0].ultimateUsed, Is.False);
        }

        [Test]
        public void ComboBreaksGuardCostsThreePowerAndCanBeUsedAgainAfterCooldown()
        {
            ChargeByHitting(0, 0, 3);
            int hpBeforeSkill = combat.Fighters[1].hp;
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 2), Is.True);
            Assert.That(combat.ResolveSkillContact(true, 2.25f), Is.EqualTo(DuelSkillContact.GuardBreak));
            Assert.That(combat.Fighters[0].MatchStats.GuardBreaks, Is.EqualTo(1));
            Assert.That(combat.FinishSkillDamage(2.25f), Is.EqualTo(18));
            Assert.That(combat.FinishSkillDamage(2.25f), Is.Zero);
            Assert.That(criticalRolls, Is.EqualTo(3));
            Assert.That(combat.Fighters[0].MatchStats.TotalDamage, Is.EqualTo(100 - hpBeforeSkill + 18));
            Assert.That(combat.Fighters[0].MatchStats.PunchHits, Is.EqualTo(3));
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(hpBeforeSkill - 18));
            combat.EndSkill(2.25f);
            ChargeByHitting(0, 3, 3);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 7.24f), Is.False);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 7.25f), Is.True);
        }

        [TestCase(0, DuelSkill.Combo)]
        [TestCase(1, DuelSkill.Super)]
        public void SkillOverlayShowsTheAttackingRightHandOnlyDuringContact(int attacker, DuelSkill skill)
        {
            ChargeByHitting(attacker, 0, 5);
            Assert.That(combat.TryStartSkill(attacker, skill, 3), Is.True);
            var frame = new DuelFrame();
            combat.WriteGeometry(frame, pose[0], pose[1], true);
            Assert.That(frame.attackCapsules, Is.Empty);

            combat.WriteGeometry(frame, pose[0], pose[1], true, true);
            Assert.That(frame.attackCapsules.Length, Is.EqualTo(1));
            var fist = frame.attackCapsules[0];
            Assert.That(fist.player, Is.EqualTo(attacker));
            Assert.That(fist.a, Is.EqualTo(HumanoidReplay.StageToUnity(pose[attacker].bones[10])));
            Assert.That(Vector3.Distance(fist.a, fist.b), Is.EqualTo(.22f).Within(.0001f));
            Assert.That(fist.radius, Is.EqualTo(.17f).Within(.0001f));

            combat.ResolveSkillContact(false, 3.25f);
            combat.WriteGeometry(frame, pose[0], pose[1], true, true);
            Assert.That(frame.attackCapsules, Is.Empty);
        }

        [Test]
        public void SkillTestModeKeepsFullPowerAndAllowsRepeatedUltimatesWithCooldown()
        {
            combat = new LiveCombat(null, null, skillTestMode: true);
            var player = combat.Fighters[0];
            Assert.That(player.power, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].power, Is.EqualTo(5));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 0), Is.True);
            Assert.That(combat.ResolveSkillContact(true, .25f), Is.EqualTo(DuelSkillContact.Block));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 8.24f), Is.False);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                float time = 8.25f + attempt;
                Assert.That(combat.TryStartSkill(0, DuelSkill.Super, time), Is.True);
                Assert.That(combat.ResolveSkillContact(false, time), Is.EqualTo(DuelSkillContact.Hit));
                Assert.That(combat.FinishSkillDamage(time), Is.EqualTo(35));
                combat.EndSkill(time);
                Assert.That(player.power, Is.EqualTo(5));
            }
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 10), Is.True);
            combat.EndSkill(10);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 14.99f), Is.False);
            Assert.That(player.power, Is.EqualTo(5));
            combat.ResetRound(15);
            Assert.That(player.power, Is.EqualTo(5));
        }

        void ChargeByHitting(int player, float time, int hits)
        {
            Hand(player, 0, 2 * (1 - player));
            for (int n = 0; n < hits; n++)
            {
                combat.Submit(player, LiveMove.Jab, 0);
                Tick(time + n * .6f);
                Assert.That(One().effectiveHit, Is.True);
            }
        }

        [Test]
        public void HeadCapsuleCoversVisualFaceAndCrownWithoutStealingChestHits()
        {
            pose[1].bones[3] = new Vector3(2, 1.75f, 0);
            pose[1].visible[3] = true;
            // Forehead height (+18 cm above Head bone, outside the old 14 cm skull-base sphere) hits head.
            Hand(0, 0, 2, 2.03f);
            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            var headHit = One();
            Assert.That(headHit.zone, Is.EqualTo("head"));
            Assert.That(headHit.contact.damage, Is.EqualTo(6));
            // Chest height still resolves to torso rather than head.
            Hand(0, 1, 2, 1.25f);
            combat.Submit(0, LiveMove.Jab, 1);
            Tick(.06f);
            Assert.That(One().zone, Is.EqualTo("torso"));
        }

        [TestCase(.398f, 1.352f, -.022f, .097f)] // TripoB9E9 vs Challenger
        [TestCase(.417f, 1.275f, -.027f, .104f)] // Nozomi/Mizore vs Challenger
        public void ShortArmStylizedAvatarsCanPunchTallOpponentFaceAtFightingRange(
            float armLength, float shoulderY, float shoulderForward, float shoulderSide)
        {
            // P0 at x=0 faces +X; P1 (Challenger) at x=MinimumGap has head recessed 5.1 cm behind hips.
            float gap = LiveArena.MinimumGap;
            pose[0] = new LiveCombatFrame();
            pose[1] = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) pose[0].visible[i] = pose[1].visible[i] = false;
            pose[1].bones[0] = new Vector3(gap, .971f, 0);
            pose[1].bones[2] = new Vector3(gap - .008f, 1.149f, 0);
            pose[1].bones[3] = new Vector3(gap + .059f, 1.395f, 0);
            pose[1].bones[4] = new Vector3(gap + .051f, 1.480f, 0);
            pose[1].visible[0] = pose[1].visible[2] = pose[1].visible[3] = pose[1].visible[4] = true;

            Vector3 shoulder = new Vector3(shoulderForward, shoulderY, -shoulderSide);
            Vector3 face = pose[1].bones[4] + Vector3.up * .08f;
            Vector3 aim = (face - shoulder).normalized;
            // Realistic 92% extension (slight natural elbow bend, not hyperextended).
            pose[0].bones[6] = shoulder + aim * (armLength * .48f);
            pose[0].bones[7] = shoulder + aim * (armLength * .92f);
            pose[0].visible[6] = pose[0].visible[7] = true;

            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            var hit = One();
            Assert.That(hit.zone, Is.EqualTo("head"));
            Assert.That(hit.contact.outcome, Is.EqualTo("hit"));
        }

        [TestCase(.398f, 1.352f, -.022f, .097f)] // TripoB9E9 vs Challenger
        [TestCase(.417f, 1.275f, -.027f, .104f)] // Nozomi/Mizore vs Challenger
        public void EnlargedHandHitboxHitsAtMediumFightingRangeAndCoversUpperChestWithoutBreakingDodge(
            float armLength, float shoulderY, float shoulderForward, float shoulderSide)
        {
            float gap = .75f;
            pose[0] = new LiveCombatFrame();
            pose[1] = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) pose[0].visible[i] = pose[1].visible[i] = false;
            pose[1].bones[0] = new Vector3(gap, .971f, 0);
            pose[1].bones[2] = new Vector3(gap - .008f, 1.149f, 0);
            pose[1].bones[3] = new Vector3(gap + .059f, 1.395f, 0);
            pose[1].bones[4] = new Vector3(gap + .051f, 1.480f, 0);
            pose[1].visible[0] = pose[1].visible[2] = pose[1].visible[3] = pose[1].visible[4] = true;

            // Horizontal shoulder-height jab at 85% extension connects cleanly on the upper chest.
            Vector3 shoulder = new Vector3(shoulderForward, shoulderY, -shoulderSide);
            pose[0].bones[6] = shoulder + Vector3.right * (armLength * .45f);
            pose[0].bones[7] = shoulder + Vector3.right * (armLength * .85f);
            pose[0].visible[6] = pose[0].visible[7] = true;
            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            var torsoHit = One();
            Assert.That(torsoHit.zone, Is.EqualTo("torso"));
            Assert.That(torsoHit.contact.outcome, Is.EqualTo("hit"));

            // Aimed head jab at 85% extension also connects at 0.75 m.
            Vector3 face = pose[1].bones[4] + Vector3.up * .08f;
            Vector3 aim = (face - shoulder).normalized;
            pose[0].bones[9] = shoulder + aim * (armLength * .45f);
            pose[0].bones[10] = shoulder + aim * (armLength * .85f);
            pose[0].visible[9] = pose[0].visible[10] = true;
            combat.Submit(0, LiveMove.Jab, 1);
            Tick(.06f);
            var headHit = One();
            Assert.That(headHit.zone, Is.EqualTo("head"));
            Assert.That(headHit.contact.outcome, Is.EqualTo("hit"));

            // A 38 cm lateral dodge still avoids the centerline head punch.
            combat.ResetRound(.12f);
            pose[1].bones[4].z = .38f;
            pose[1].bones[3].z = .38f;
            pose[1].bones[2].z = .38f;
            pose[1].bones[0].z = .38f;
            combat.Submit(0, LiveMove.Jab, 1);
            Tick(.12f);
            combat.FlushContacts();
            Assert.That(combat.Events, Is.Empty);
        }

        [Test]
        public void OccludedElbowUsesShoulderAxisForHandExtensionAndCloseHookConnects()
        {
            float gap = .75f;
            pose[0] = new LiveCombatFrame();
            pose[1] = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) pose[0].visible[i] = pose[1].visible[i] = false;
            pose[1].bones[0] = new Vector3(gap, .971f, 0);
            pose[1].bones[2] = new Vector3(gap - .008f, 1.149f, 0);
            pose[1].bones[3] = new Vector3(gap + .059f, 1.395f, 0);
            pose[1].bones[4] = new Vector3(gap + .051f, 1.480f, 0);
            pose[1].visible[0] = pose[1].visible[2] = pose[1].visible[3] = pose[1].visible[4] = true;

            // Elbow occluded (visible[6] = false), shoulder + wrist visible: hand still extends forward.
            pose[0].bones[5] = new Vector3(-.022f, 1.352f, -.097f);
            pose[0].bones[7] = pose[0].bones[5] + Vector3.right * (.398f * .85f);
            pose[0].visible[5] = pose[0].visible[7] = true;
            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            Assert.That(One().contact.outcome, Is.EqualTo("hit"));

            // Close-range 90-degree hook (forearm pointing sideways along +Z) still connects at 0.58 m.
            combat.ResetRound(.10f);
            float closeGap = .58f;
            pose[1].bones[0].x = closeGap;
            pose[1].bones[2].x = closeGap - .008f;
            pose[1].bones[3].x = closeGap + .059f;
            pose[1].bones[4].x = closeGap + .051f;
            pose[0].bones[9] = new Vector3(.30f, 1.35f, -.22f);
            pose[0].bones[10] = new Vector3(.30f, 1.35f, 0);
            pose[0].visible[9] = pose[0].visible[10] = true;
            combat.Submit(0, LiveMove.Hook, 1);
            Tick(.10f);
            Assert.That(One().contact.outcome, Is.EqualTo("hit"));
        }
    }
}
