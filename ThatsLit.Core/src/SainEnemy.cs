using EFT;
using System;
using System.Linq.Expressions;

namespace ThatsLit
{
    // SAIN's types are not referenced at build time.
    internal static class SainEnemy
    {
        internal static Func<object, EnemyInfo> EnemyInfoGetter(Type enemyType)
        {
            var enemy = Expression.Parameter(typeof(object));
            return Expression.Lambda<Func<object, EnemyInfo>>(
                Expression.PropertyOrField(Expression.Convert(enemy, enemyType), "EnemyInfo"), enemy).Compile();
        }
    }
}
