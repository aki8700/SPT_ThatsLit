using EFT;
using HarmonyLib;
using System;
using System.Linq.Expressions;
using System.Reflection;

namespace ThatsLit
{
    // SAIN's types are not referenced at build time.
    internal static class SainEnemy
    {
        internal static Func<object, EnemyInfo> TryCreateEnemyInfoGetter(Type enemyType)
        {
            if (enemyType == null
                || enemyType.IsByRef
                || enemyType.IsPointer
                || enemyType == typeof(void)
                || enemyType.ContainsGenericParameters)
            {
                return null;
            }

            try
            {
                MemberExpression memberExpr = null;
                Type memberType = null;
                var enemy = Expression.Parameter(typeof(object), "enemy");
                var typedEnemy = Expression.Convert(enemy, enemyType);

                PropertyInfo prop = AccessTools.Property(enemyType, "EnemyInfo");
                if (prop != null
                    && prop.GetIndexParameters().Length == 0
                    && typeof(EnemyInfo).IsAssignableFrom(prop.PropertyType))
                {
                    MethodInfo getter = prop.GetGetMethod(true);
                    if (getter != null && !getter.IsStatic)
                    {
                        memberExpr = Expression.Property(typedEnemy, prop);
                        memberType = prop.PropertyType;
                    }
                }

                if (memberExpr == null)
                {
                    FieldInfo field = AccessTools.Field(enemyType, "EnemyInfo");
                    if (field != null
                        && !field.IsStatic
                        && typeof(EnemyInfo).IsAssignableFrom(field.FieldType))
                    {
                        memberExpr = Expression.Field(typedEnemy, field);
                        memberType = field.FieldType;
                    }
                }

                if (memberExpr == null)
                    return null;

                Expression body = memberType == typeof(EnemyInfo)
                    ? (Expression)memberExpr
                    : Expression.Convert(memberExpr, typeof(EnemyInfo));
                return Expression.Lambda<Func<object, EnemyInfo>>(body, enemy).Compile();
            }
            catch
            {
                return null;
            }
        }
    }
}
