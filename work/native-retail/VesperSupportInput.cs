using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class VesperSupportInput
{
    public static void Apply(int observedTick,int startTick,int actor,ref ClientInputData input)
    {
        input.InputFlags=InputFlags.None;
        input.InputDirection=new Vector2(0,0);
        input.HoveredGameObject=default(GameObjectId);
        int age=observedTick-startTick;
        if(startTick>=0 && actor==200) {
            input.HoveredGameObject=new GameObjectId(202,1);
            input.AimDirection=new Vector2(1,0);input.AimLength=6f;
            if(age>=113 && age<124) input.InputFlags=InputFlags.Ability5;
            if(age>=146 && age<157) input.InputFlags=InputFlags.Ability6;
            if(age>=426 && age<437) input.InputFlags=InputFlags.EXAbility2;
        } else if(startTick>=0 && actor==202) {
            if(age>=318 && age<334) input.InputDirection=new Vector2(0,1);
            if(age>=352 && age<368) input.InputDirection=new Vector2(0,-1);
            if(input.InputDirection.Y!=0f) input.InputFlags=InputFlags.Move;
        }
        input.LocalSpaceInputDirection=input.InputDirection;
    }
}
