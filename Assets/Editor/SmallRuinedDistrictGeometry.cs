using System;
using UnityEngine;

namespace AlphaProject.Editor
{
    public static partial class SmallRuinedDistrict
    {
        private static void Building(string name,Vector2 center,float width,float depth,float height,Material material,int storeys,int entranceFace)
        {
            float min=Ground(center.x,center.y),max=min;
            foreach(float dx in new[]{-width*.5f,0f,width*.5f})
            foreach(float dz in new[]{-depth*.5f,0f,depth*.5f})
            { float h=Ground(center.x+dx,center.y+dz); min=Mathf.Min(min,h); max=Mathf.Max(max,h); }
            if(max-min>1.5f) throw new InvalidOperationException("Building site is too steep: "+name+" relief="+(max-min));
            Transform building=Group(district,name); building.localPosition=new Vector3(center.x,max+.12f,center.y);
            var walls=new RuinsMeshBuilder(); var structure=new RuinsMeshBuilder(); var metal=new RuinsMeshBuilder(); var rubble=new RuinsMeshBuilder();
            // A shallow foundation follows the footprint; the interior remains accessible.
            structure.Box(new Vector3(0f,-.16f,0f),new Vector3(width,.32f,depth));
            if(max-min>.15f) structure.Box(new Vector3(0,-.33f-(max-min)*.5f,0),new Vector3(width,max-min,depth));
            Vector3[] corners={new Vector3(-width*.5f,0,-depth*.5f),new Vector3(width*.5f,0,-depth*.5f),new Vector3(width*.5f,0,depth*.5f),new Vector3(-width*.5f,0,depth*.5f)};
            for(int face=0;face<4;face++)
                Facade(walls,metal,corners[face],corners[(face+1)%4],height,storeys,face==entranceFace,face==(entranceFace+2)%4);

            float floorHeight=height/storeys;
            if(storeys>1)
            {
                // A broken upper floor leaves most of the ruin open to the sky.
                structure.Box(new Vector3(-width*.28f,floorHeight,depth*.15f),new Vector3(width*.42f,.26f,depth*.66f));
                structure.Box(new Vector3(width*.30f,floorHeight,-depth*.27f),new Vector3(width*.34f,.26f,depth*.38f));
                structure.Beam(new Vector3(-width*.45f,floorHeight,-depth*.30f),new Vector3(width*.36f,floorHeight,-depth*.30f),.30f,.35f);
                structure.Box(new Vector3(-width*.28f,floorHeight*.5f,depth*.17f),new Vector3(.42f,floorHeight,.42f));
                structure.Box(new Vector3(width*.30f,floorHeight*.5f,-depth*.30f),new Vector3(.42f,floorHeight,.42f));
                // Collapsed slabs sit inside the footprint rather than bridging the road.
                structure.Box(new Vector3(width*.12f,.60f,depth*.12f),new Vector3(width*.43f,.28f,depth*.27f),Quaternion.Euler(14f,17f,-11f));
                metal.Beam(new Vector3(-width*.18f,floorHeight+.1f,depth*.37f),new Vector3(width*.16f,.5f,depth*.17f),.14f,.21f);
            }
            else
            {
                structure.Box(new Vector3(-width*.27f,height*.86f,depth*.23f),new Vector3(width*.40f,.20f,depth*.38f),Quaternion.Euler(6,0,-5));
                metal.Beam(new Vector3(-width*.35f,height*.81f,-depth*.15f),new Vector3(width*.28f,.65f,depth*.18f),.17f,.23f);
            }
            // Exposed reinforcing bars and masonry fragments give the broken silhouette depth.
            for(int i=0;i<8;i++)
            {
                float x=R(-width*.44f,width*.44f), z=depth*.49f;
                metal.Beam(new Vector3(x,height*.68f,z),new Vector3(x+R(-.25f,.25f),height*.68f+R(.35f,.95f),z+R(-.2f,.2f)),.035f,.035f);
            }
            for(int i=0;i<32;i++)
            {
                int edge=i%4; float x,z;
                if(edge<2) { x=(edge==0?-1:1)*width*.43f+R(-.5f,.5f); z=R(-depth*.40f,depth*.42f); }
                else { x=R(-width*.43f,width*.43f); z=(edge==2?-1:1)*depth*.43f+R(-.5f,.5f); }
                float size=R(.28f,1.0f);
                rubble.Box(new Vector3(x,size*.20f,z),new Vector3(size,R(.17f,.45f),size*R(.65f,1.6f)),Quaternion.Euler(R(-15,15),R(0,180),R(-16,16)));
            }
            Bake(building,"Chipped Walls with Open Windows",walls,material,true);
            Bake(building,"Foundations and Broken Floor Slabs",structure,concrete,true);
            Bake(building,"Exposed Rusted Beams and Rebar",metal,rust,false);
            Bake(building,"Collapsed Masonry",rubble,concrete,true);
        }

        private static void Facade(RuinsMeshBuilder walls,RuinsMeshBuilder bars,Vector3 a,Vector3 b,float height,int storeys,bool entrance,bool breached)
        {
            float length=Vector3.Distance(a,b); Vector3 direction=(b-a).normalized;
            int bays=Mathf.Max(3,Mathf.RoundToInt(length/3.4f)); float spacing=length/bays, pier=.54f, floorHeight=height/storeys;
            float[] tops=new float[bays+1];
            for(int i=0;i<=bays;i++)
            {
                float fraction=(float)i/bays;
                float damage=breached?Mathf.Lerp(.30f,.86f,fraction):Mathf.Lerp(.68f,1.02f,Mathf.PerlinNoise(fraction*3.1f+a.x,23f+a.z));
                tops[i]=height*damage;
                Vector3 p=a+direction*(i*spacing);
                Vector3 from=p-direction*(i==0?0:pier*.5f),to=p+direction*(i==bays?0:pier*.5f);
                if(i==0) to=p+direction*pier; if(i==bays) from=p-direction*pier;
                walls.BrokenWall(from,to,0f,tops[i],tops[i]*R(.92f,1.03f),.40f,.20f);
            }
            for(int bay=0;bay<bays;bay++)
            {
                Vector3 from=a+direction*(bay*spacing+pier*.55f),to=a+direction*((bay+1)*spacing-pier*.55f);
                float capA=tops[bay],capB=tops[bay+1];
                bool door=entrance && bay==bays/2;
                bool collapse=breached && (bay==0||bay==1);
                for(int level=0;level<storeys;level++)
                {
                    float floor=level*floorHeight;
                    float sill=floor+(level==0?.88f:.75f),lintel=floor+Mathf.Min(2.7f,floorHeight-.48f);
                    if(!(level==0 && (door||collapse)))
                        walls.BrokenWall(from,to,floor,Mathf.Min(sill,capA),Mathf.Min(sill,capB),.36f,.07f);
                    if(collapse && level==0) continue;
                    float topA=Mathf.Min((level+1)*floorHeight,capA), topB=Mathf.Min((level+1)*floorHeight,capB);
                    if(topA>lintel+.15f && topB>lintel+.15f)
                    {
                        walls.BrokenWall(from,to,lintel,topA,topB,.36f,level==storeys-1?.32f:.08f);
                        if((bay+level)%3==0)
                            bars.Beam(from+Vector3.up*(lintel+.08f),to+Vector3.up*(lintel+.08f),.055f,.045f);
                    }
                }
            }
        }

        private static void BuildDebrisAndProps()
        {
            Transform group=Group(district,"06 Rubble and Street Remains");
            var rubble=new RuinsMeshBuilder(); var steel=new RuinsMeshBuilder(); var fixtures=new RuinsMeshBuilder(); var vegetation=new RuinsMeshBuilder();
            // Upgrade the two pre-existing ruined shells with broken upper edges and fallen beams.
            rubble.BrokenWall(new Vector3(-21f,0,27f),new Vector3(-21f,0,49f),5f,5.75f,5.18f,.78f,.42f);
            rubble.BrokenWall(new Vector3(21f,0,27f),new Vector3(21f,0,51f),4.2f,4.90f,4.42f,.78f,.36f);
            rubble.BrokenWall(new Vector3(-21f,0,49f),new Vector3(-9f,0,49f),4.2f,5.12f,4.40f,.78f,.32f);
            rubble.Box(new Vector3(-16f,3.15f,40f),new Vector3(8f,.24f,8f));
            rubble.Box(new Vector3(-16f,1.55f,42f),new Vector3(.4f,3.1f,.4f));
            rubble.Box(new Vector3(15f,.65f,40f),new Vector3(6.5f,.24f,7f),Quaternion.Euler(10,16,-12));
            steel.Beam(new Vector3(-20,4.8f,34),new Vector3(-11,.65f,43),.22f,.25f);
            steel.Beam(new Vector3(20,4.5f,46),new Vector3(10,.5f,48),.20f,.25f);
            for(int i=0;i<9;i++)
                steel.Beam(new Vector3(-20.7f,5.2f,30f+i*2f),new Vector3(-20.7f+R(-.2f,.2f),R(5.7f,6.2f),30f+i*2f),.035f,.035f);

            Vector2[] piles={new Vector2(-25,-22),new Vector2(-10,-31),new Vector2(-38,20),new Vector2(26,16),new Vector2(-18,53),new Vector2(23,50),new Vector2(13,68),new Vector2(-13,68)};
            foreach(Vector2 pile in piles)
            for(int i=0;i<16;i++)
            {
                float x=pile.x+R(-2.2f,2.2f),z=pile.y+R(-2.0f,2.0f),size=R(.25f,1.0f);
                rubble.Box(new Vector3(x,Ground(x,z)+size*.24f,z),new Vector3(size,R(.15f,.60f),size*R(.6f,1.5f)),Quaternion.Euler(R(-24,24),R(0,180),R(-25,25)));
            }
            foreach(Vector2 p in new[]{new Vector2(-6.1f,-30),new Vector2(6.3f,8),new Vector2(-6.2f,44),new Vector2(27,-12)})
            {
                float y=Ground(p.x,p.y);
                Vector3 foot=new Vector3(p.x,y,p.y),top=foot+new Vector3(.22f,4.4f,.12f);
                steel.Beam(foot,top,.10f,.10f);
                Vector3 arm=top+new Vector3(p.x<0?1.1f:-1.1f,.1f,0);
                steel.Beam(top,arm,.075f,.075f);
                fixtures.Box(arm-new Vector3(0,.09f,0),new Vector3(.65f,.16f,.28f),Quaternion.Euler(0,0,p.x<0?-9:9));
                rubble.Box(foot+Vector3.up*.08f,new Vector3(.38f,.16f,.38f));
            }
            // One fallen light, parked outside the main walking corridor.
            steel.Beam(new Vector3(-14,Ground(-14,20)+.25f,20),new Vector3(-20,Ground(-20,16)+.35f,16),.13f,.13f);
            fixtures.Box(new Vector3(-20,Ground(-20,16)+.27f,16),new Vector3(.7f,.25f,.4f),Quaternion.Euler(7,30,22));
            // A few knee-high concrete barriers and a rusted sign frame give street-scale cues.
            foreach(Vector2 p in new[]{new Vector2(-31,54),new Vector2(29,53),new Vector2(35,-18)})
                rubble.Box(new Vector3(p.x,Ground(p.x,p.y)+.42f,p.y),new Vector3(2.7f,.84f,.65f),Quaternion.Euler(0,R(-18,18),0));
            steel.Beam(new Vector3(-7,0,-36),new Vector3(-7,2.8f,-36),.07f,.07f);
            fixtures.Box(new Vector3(-7,2.45f,-36),new Vector3(1.3f,.55f,.07f),Quaternion.Euler(0,12,-8));

            // Sparse weeds grow in kerb cracks. Small detail has no collision.
            for(int patch=0;patch<85;patch++)
            {
                float x=(patch%2==0?-1f:1f)*R(4.3f,5.1f),z=R(-36f,57f);
                if(Mathf.Abs(z+8)<5) continue;
                float y=Ground(x,z)+.12f;
                for(int blade=0;blade<5;blade++)
                {
                    Vector3 a=new Vector3(x+R(-.22f,.22f),y,z+R(-.22f,.22f));
                    Vector3 b=a+new Vector3(R(-.1f,.1f),R(.16f,.38f),R(-.1f,.1f));
                    Vector3 side=new Vector3(.025f,0,.018f);
                    vegetation.Quad(a-side,b-side*.12f,b+side*.12f,a+side,.5f);
                }
            }
            Bake(group,"Large Rubble and Broken Ruin Edges",rubble,concrete,true);
            Bake(group,"Rusted Street Poles and Fallen Beams",steel,rust,false);
            Bake(group,"Dead Street Fixtures",fixtures,dark,false);
            Bake(group,"Sparse Weeds in Pavement Cracks",vegetation,weeds,false);
        }
    }
}
