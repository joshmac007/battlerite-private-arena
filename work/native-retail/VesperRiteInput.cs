using Gameplay;
using Gameplay.GameObjects;
using MathCore;

// Peer 200 equips Long Memory and Passing Note. Peer 202 equips Quickstep.
internal static class VesperRiteInput
{
    static bool Hold(int age,int at) {return age>=at && age<at+9;}

    public static void Apply(int tick,int start,int actor,Vector2 position,ref ClientInputData input)
    {
        int age=tick-start;
        input.InputFlags=InputFlags.None;
        input.InputDirection=input.LocalSpaceInputDirection=new Vector2(0,0);
        input.HoveredGameObject=default(GameObjectId);
        if(start<0 || age<0 || (actor!=200 && actor!=202)) return;
        var ray=new Vector2(0,4)-position;
        input.AimLength=ray.Length();
        input.AimDirection=input.AimLength>0 ? ray.Normalized : new Vector2(0,1);
        if(Hold(age,49)) input.InputFlags=InputFlags.Ability1;
        if(Hold(age,363) || Hold(age,411)) input.InputFlags=InputFlags.Ability7;
        if(actor==200) {
            if(Hold(age,113)) {
                input.HoveredGameObject=new GameObjectId(202,1);
                input.InputFlags=InputFlags.Ability5;
            }
            if(Hold(age,146)) {
                input.AimDirection=new Vector2(1,0);input.AimLength=6;
                input.InputFlags=InputFlags.Ability6;
            }
        } else if(Hold(age,245)) {
            input.AimDirection=new Vector2(1,0);input.AimLength=1;
            input.InputFlags=InputFlags.Ability3;
        }
        // Both actors perform the same held walk. They end well inside the arena.
        if(age>=192 && age<234) input.InputDirection=new Vector2(0,1);
        if(age>=262 && age<300) input.InputDirection=new Vector2(0,-1);
        if(input.InputDirection.Y!=0) input.InputFlags|=InputFlags.Move;
        input.LocalSpaceInputDirection=input.InputDirection;
    }
}
