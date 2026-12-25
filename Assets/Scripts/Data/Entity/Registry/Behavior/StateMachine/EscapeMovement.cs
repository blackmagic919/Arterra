using System;
using Arterra.Core.Events;
using Unity.Mathematics;

namespace Arterra.Data.Entity.Behavior {
    internal sealed class EscapeMovement {
        private readonly BehaviorEntity.Animal self;
        private readonly FleeBehaviorSettings flee;
        private readonly Movement movement;
        private readonly MMove modes;
        private readonly PathFinderBehavior path;
        private readonly Modifier mod;

        public EscapeMovement(BehaviorEntity.Animal self, BehaviorEntity.AnimalSetting setting) {
            this.self = self;
            if (!setting.Is(out flee) || !setting.Is(out movement) || !self.Is(out path))
                throw new InvalidOperationException("Escape movement requires Flee, Movement, and Pathfinding.");
            setting.Is(out modes);
            self.Is(out mod);
        }

        public bool HasPath => path.pathFinder.hasPath;
        public float SearchDistance => Modifier.Get(mod, MSettings.SearchEnemyDist, flee.detectDist);

        public bool TryPlan(Entity threat, EntitySMTasks task) {
            float3 direction = self.position - threat.position;
            int3 origin = path.GetPathOrigin(task);
            if (!path.FindPathAlongRay(task, origin, ref direction, flee.fleeDist + 1,
                MMove.Profile(modes, task, self.settings), EntityJob.cxt, out var route) ||
                route is not { Length: > 0 }) return false;

            path.SetPath(origin, route);
            return true;
        }

        public void Follow(EntitySMTasks task) {
            float speed = MMove.Speed(modes, task, mod, MSettings.RunSpeed, movement.runSpeed);
            Movement.FollowStatic(self, self.PathCollider, ref path.pathFinder,
                MMove.Profile(modes, task, self.settings), speed, movement.rotSpeed,
                self.DeltaTime, GameEvent.Action_Run, MMove.MovementType(modes, task));
        }
    }
}
