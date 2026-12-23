// Generates original vector explanations, never reads a game installation.
using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

class Examples
{
    const int W=960,H=540,N=72;
    const string white="F4F6FE",mint="4AE8AC",violet="BCABFF",dim="B6C5DC",amber="FFB55F",
        cyan="53DAFF",red="FF7574",night="101622",panel="202B40",line="485B77";
    static Graphics g;
    static float t, u, wave;
    static int stage;
    static Color C(string code) => ColorTranslator.FromHtml("#"+code);
    static void Rect(float x,float y,float w,float h,string c,int radius=9)
    {
        if(w<=0 || h<=0)return;
        float r=Math.Min(Math.Min(w,h),radius*2);
        using(var path=new GraphicsPath())
        using(var brush=new SolidBrush(C(c))){
            if(r<2) { g.FillRectangle(brush,x,y,w,h);return; }
            path.AddArc(x,y,r,r,180,90); path.AddArc(x+w-r,y,r,r,270,90);
            path.AddArc(x+w-r,y+h-r,r,r,0,90); path.AddArc(x,y+h-r,r,r,90,90);
            path.CloseFigure(); g.FillPath(brush,path);
        }
    }
    static void L(float x,float y,float a,float b,string color,float size=2)
    {
        using(var pen=new Pen(C(color),size)) g.DrawLine(pen,x,y,a,b);
    }
    static void P(string color,params float[] coords)
    {
        var points = new PointF[coords.Length/2];
        for(int i=0;i<points.Length;i++) points[i]=new PointF(coords[i*2],coords[i*2+1]);
        using(var brush=new SolidBrush(C(color))) g.FillPolygon(brush,points);
    }
    static void Dot(float x,float y,float r,string c,float stroke=0)
    {
        if(stroke>0) { using(var pen=new Pen(C(c),stroke)) g.DrawEllipse(pen,x-r,y-r,r*2,r*2); }
        else using(var b=new SolidBrush(C(c))) g.FillEllipse(b,x-r,y-r,r*2,r*2);
    }
    static void Text(string s,float x,float y,float size,string c=white,bool bold=true,bool left=false)
    {
        using(var f=new Font(bold?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(C(c)))
        using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
            fmt.Alignment=left?StringAlignment.Near:StringAlignment.Center;
            fmt.LineAlignment=StringAlignment.Center;
            g.DrawString(s,f,b,x,y,fmt);
        }
    }
    static string Step(string a,string b,string c) => stage==0?a:stage==1?b:c;
    static void Hint(string a,string b,string c)
    {
        Text(Step(a,b,c),480,478,26,white);
        for(int i=0;i<3;i++)Rect(390+i*62,512,54,4,i<=stage?mint:line);
    }
    static void Pointer(float x,float y)
    {
        if(u>.46f && u<.88f) Dot(x,y,(u-.4f)*63,cyan,3);
        P(white,x,y,x+2,y+31,x+10,y+23,x+18,y+37,x+24,y+34,x+16,y+20,x+28,y+19);
    }
    static void Land()
    {
        P("233346",0,242,126,150,184,190,258,123,340,210,448,163,590,272,791,125,960,205,960,419,0,419);
        P("384C5E",0,278,132,205,290,275,398,210,522,283,711,224,865,162,960,217,960,419,0,419);
        P("223F43",0,317,147,251,280,304,430,258,604,320,758,280,960,249,960,419,0,419);
        P("1C3237",0,368,530,310,960,374,960,419,0,419);
        for(int i=0;i<11;i++){
            int x=i<6?18+32*i:555+34*i;
            int y=305+i%3*20;
            P("142A32",x-18,y,x,y-83,x+19,y);
            P("142A32",x-24,y+27,x,y-53,x+25,y+27);
        }
        L(0,419,960,419,line,1);
    }
    static void Tank(float x,float y,float s,string c,bool mirror=false)
    {
        var state=g.Save();
        g.TranslateTransform(x,y); g.ScaleTransform(mirror?-s:s,s);
        Rect(-116,26,232,12,"101E25",6);
        Rect(-105,-8,210,42,"0C131D",22);
        for(int i=-4;i<=4;i++){Dot(22*i,13,9,"52616A");Dot(22*i,13,5,"24343D");}
        P(c,-120,-28,68,-31,121,-13,99,0,-103,0);
        P("314252",-105,-19,10,-16,61,-4,-102,-5);
        Rect(-42,-71,42,12,c,3);
        P(c,-65,-29,-56,-59,-19,-66,32,-62,61,-42,49,-29);
        Rect(37,-54,142,10,c,2);Rect(169,-58,30,18,c,2);
        L(-55,-51,-20,-54,"CBD7DE",3);
        P("304752",-59,-31,20,-42,44,-30);
        for(int i=0;i<5;i++) L(-92+i*26,-15,-78+i*26,-14,"79959A",3);
        g.Restore(state);
    }
    static void Aim(float x,float y,float r,string c=mint)
    {
        Dot(x,y,r,c,2);
        L(x-r-17,y,x-13,y,white);L(x+13,y,x+r+17,y,white);
        L(x,y-r-15,x,y-13,white);L(x,y+13,x,y+r+15,white);
        Dot(x,y,5,c);
    }
    static void Slider(float x,float y,float length,float pos,string c)
    {
        Rect(x,y-4,length,8,line);Rect(x,y-4,length*pos,8,c);Dot(x+length*pos,y,13,c);Dot(x+length*pos,y,6,white);
    }
    static void Box(float x,float y,float w,float h,string label,string c)
    {Rect(x,y,w,h,panel);Text(label,x+w/2,y+h/2,27,c);}
    static void Statistics()
    {
        // The two rosters keep their original font and layout in all three steps.
        void Team(float left, string heading, string color, string[] names, string[] wins)
        {
            Rect(left,94,226,304,panel);
            Text(heading,left+113,126,26,color);
            L(left+15,157,left+211,157,color,2);
            for(int i=0;i<names.Length;i++){
                float y=188+56*i;
                if(i>0)L(left+15,y-28,left+211,y-28,line,1);
                Text(names[i],left+17,y,23,white,true,true);
                Text(wins[i]+" %",left+164,y,22,color);
            }
        }
        Team(22,"Союзники",mint,new[]{"North","Comet","Orion","Atlas"},new[]{"54,3","58,1","61,7","49,5"});
        Team(712,"Противники",red,new[]{"Nova","Draco","Sirius","Vega"},new[]{"52,1","56,3","49,8","51,2"});

        if(stage!=2){
            float scale=stage==0?1f:1.25f;
            Rect(268,94,424,116,night);
            Text("Вероятность победы",480,124,25*scale);
            Text("62,4 %",480,172,43*scale,mint);
        }
        Rect(268,224,424,174,panel);
        Text("Alt + K",480,250,25,violet);
        L(286,275,674,275,line,1);
        Text("Прогноз",289,307,24,white,true,true);
        Text("Шрифт прогноза",289,364,24,stage==2?dim:white,true,true);
        Rect(532,284,141,46,night);
        Rect(532,341,141,46,night);
        Text(stage==2?"Выкл.":"Вкл.",597,307,25,stage==2?amber:mint);
        Text(stage==0?"100 %":"125 %",597,364,25,stage==2?dim:cyan);

        // A click ends each step. The pointer never covers the selected value.
        if(stage<2 || u<.32f){
            float move=Math.Max(0,Math.Min(1,(u-.32f)*3));
            move=move*move*(3-2*move);
            float y=stage==0?371:stage==1?371-57*move:314;
            if(stage<2 && u>.77f) Dot(652,y,4+62*(u-.77f),cyan,2);
            P(white,652,y,654,y+25,661,y+18,667,y+29,672,y+26,666,y+15,675,y+15);
        }
        Hint("Нажмите Alt + K и выберите размер шрифта","Меняется только шрифт прогноза в центре","Прогноз отключён, списки команд остаются");
    }
    static void Map()
    {
        Rect(244,81,472,332,"354A48");
        P("657855",265,154,337,89,524,98,471,195,323,259,257,242);
        P("536B50",679,221,702,284,632,402,451,398,499,290);
        for(int i=0;i<6;i++) L(260+i*88,96,260+i*88,398,"526B69",1);
        for(int i=0;i<5;i++) L(260,98+i*74,700,98+i*74,"526B69",1);
        L(325,411,432,246,"7599AF",16);L(432,246,634,85,"7599AF",16);
        L(248,164,481,264,"AD9C75",6);L(481,264,711,251,"AD9C75",6);
        for(int i=0;i<6;i++)Rect(491+i%3*29,222+i/3*55,21,24,night,2);
    }
    static void Transfer(bool equipment)
    {
        string item=equipment?"Трофейный досылатель":"Летний камуфляж";
        float progress=stage==2?Math.Min(1,u*1.6f):0;
        progress=progress*progress*(3-2*progress);
        bool done=progress>=1;
        Rect(50,93,430,305,panel);
        Text(equipment?"Оборудование":"Внешний вид",75,126,29,white,true,true);
        if(equipment)
            Text("Бесплатный демонтаж по WoT Plus",75,170,21,mint,true,true);
        else{
            Rect(76,157,25,25,mint,4);
            L(80,169,86,175,night,3);
            L(86,175,97,163,night,3);
            Text("На другой технике",114,169,23,mint,true,true);
        }
        Rect(72,201,386,173,done?mint:stage==0?line:violet);
        Rect(74,203,382,169,night);
        Text(item,265,295,26);
        Text("На складе "+(done?(equipment?1:4):0),265,342,23,done?mint:dim);
        void Icon(float x,float y,bool active)
        {
            Rect(x-37,y-29,74,58,panel);
            if(equipment){
                string accent=active?"ECA9C3":line;
                for(int j=0;j<3;j++){
                    float a=x-17+17*j;
                    P(accent,a-6,y-9,a,y-21,a+6,y-9,a+6,y+14,a-6,y+14);
                    Rect(a-7,y+16,14,4,accent,1);
                }
            }else{
                Rect(x-24,y-18,48,36,active?mint:line,4);
                string accent=active?"247970":night;
                P(accent,x-24,y+12,x-24,y-9,x-8,y-18,x+7,y-18);
                P(accent,x+24,y+1,x+24,y+14,x+12,y+18,x-7,y+18);
            }
        }
        Icon(265,243,done);
        if(stage==1){
            const string bulkColor="C3B0FF";
            string[] actions=equipment
                ?new[]{"Снять со всех (3)","Снять с ИС-7","Снять с ИС-3","Снять с Т-44"}
                :new[]{"Снять со всех (4)","Снять с ИС-7","Снять с ИС-3 (1 из 2)","Снять с Т-44"};
            int height=66*actions.Length, top=246-height/2;
            Rect(498,top-1,434,height+2,line,6);
            Rect(499,top,432,height,"191E2C",5);
            int choice=equipment?actions.Length-1:0;
            for(int i=0;i<actions.Length;i++){
                float rowY=top+33+66*i;
                bool selected=i==choice&&u>.46f;
                if(selected)Rect(499,rowY-33,432,66,i==0?"473369":"544275",5);
                if(i>0)L(500,rowY-33,930,rowY-33,line,1);
                if(i==0){
                    Tank(581,rowY-5,.20f,"8B6DFF");
                    Tank(555,rowY+11,.20f,bulkColor);
                }else Tank(569,rowY+4,.25f,selected?white:dim);
                Text(actions[i],632,rowY,22,i==0?bulkColor:selected?white:dim,true,true);
            }
            float move=Math.Min(1,u*2.5f);
            move=move*move*(3-2*move);
            Pointer(900-37*move,245+(top+23+66*choice-245)*move);
        }else{
            Text(done?(equipment?"Снято с Т-44":"Снято с трёх машин"):"На трёх машинах",705,129,25,done?mint:dim);
            Tank(670,295,1.14f,"879AAE");
            if(progress==0&&!equipment){
                var s=g.Save();
                g.TranslateTransform(670,295);
                g.ScaleTransform(1.14f,1.14f);
                P(mint,-120,-28,68,-31,121,-13,99,0,-103,0);
                P("247970",-52,-29,-31,-29,-12,0,-44,0);
                P("247970",19,-30,37,-30,21,0,4,0);
                P("247970",-91,-28,-60,-29,-48,-18,-81,-19);
                P("247970",40,-30,65,-30,92,-8,55,-12);
                g.Restore(s);
            }
            if(done){
                Dot(705,181,20,mint,3);
                L(694,181,702,189,mint,4);
                L(702,189,716,172,mint,4);
            }else{
                float rise=Math.Max(0,Math.Min(1,(progress-.24f)/.51f));
                Icon(705-440*progress,181+62*rise*rise*(3-2*rise),true);
            }
        }
        if(stage==0)Pointer(448-46*Math.Min(1,u*2),338-12*Math.Min(1,u*2));
        Hint(equipment?"Свободных копий нет. Нажмите на карточку оборудования":"Фильтр «На другой технике» включён при открытии",
             equipment?"Выберите «Снять с Т-44», чтобы вернуть одну копию"
                      :"«Снять со всех (4)» вернёт на склад все четыре копии",
             "Экран остаётся открытым. Установите предмет как обычно");
    }
    static void Scene(string key)
    {
        float p = Math.Min(1,u*2), x=290+380*wave;
        float amount=stage==0?.7f:stage==1?.7f-.45f*p:.25f+.65f*p;
        switch(key)
        {
            case "EquipmentTransfer":
            case "ExteriorTransfer":
                Transfer(key=="EquipmentTransfer"); break;
            case "Settings":
                Rect(110,97,740,290,panel);
                Box(146,118,138,53,"Alt + K",violet);
                Text("Цвет и положение",475,146,30);
                for(int i=0;i<5;i++) Dot(243+i*52,234,19,new[]{mint,cyan,violet,amber,red}[i]);
                Dot(stage==0?243:347,234,25,white,3);
                float left=stage==2?516+125*p:516, top=stage==2?287-91*p:287;
                Rect(left,top,153,62,night); Text("245 м",left+77,top+31,30,stage==0?mint:violet);
                Pointer(stage==0?265:stage==1?350:left+91,stage<2?240:top+38);
                Hint("Откройте настройки сочетанием Alt + K","Выберите цвет показателя","Перетащите панель в удобное место"); break;
            case "SensitivityEditor":
            case "BreakageSound":
            case "ShotSound":
                bool mouse=key=="SensitivityEditor", hit=key=="BreakageSound";
                Rect(118,107,724,277,panel);
                Text(mouse?"Чувствительность мыши":hit?"Разрушение объектов":"Выстрелы других танков",480,151,30);
                float v=mouse?(stage==0?0.5f:0.36f):amount;
                if(!mouse)for(int i=0;i<56;i++){
                    float a=5+51*v*(float)Math.Abs(Math.Sin(i*2.7+t*36)*Math.Cos(i*.22f));
                    Rect(174+i*11,232-a,7,a*2,mint,3);
                }
                else Text(Step("0,50","0,36","0,36"),480,232,48,mint);
                Slider(185,320,418,v,cyan);
                Box(649,292,126,57,mouse?Step("0,50","0,36","0,36"):((int)(v*100))+" %",cyan);
                Pointer(mouse?717:185+418*v,329);
                if(mouse) Hint("Откройте настройки мыши","Введите точное значение в поле","Ползунок занимает нужное положение");
                else Hint(hit?"Настройте громкость разрушений":"Настройте громкость выстрелов союзников и врагов","Уменьшите громкость эффекта","Увеличьте громкость эффекта");break;
            case "Marker":
                Land();Tank(448,324,1.22f,"93A8AE");Aim(449,279,45);
                if(stage==1) { L(668,289,668,169,amber,4); Dot(668,289,23+wave*8,amber,3); Box(554,123,231,53,"Метка",amber); }
                else Box(331,110,233,54,"В атаку!",red);
                Hint("Первая команда адресована танку","Второе нажатие ставит метку на местности","Следующее нажатие снова даёт команду");break;
            case "Marks":
                Rect(149,97,662,299,panel);
                Text("Отметки на стволе",480,146,30);
                float score=stage==0?82.3f:stage==1?82.3f+2.2f*p:84.5f+.7f*p;
                Text(score.ToString("0.00")+" %",480,226,61,mint);
                Rect(202,300,552,15,line);Rect(202,300,552*score/100,15,mint);
                foreach(int n in new[]{65,85,95}){float xx=202+552*n/100;L(xx,290,xx,324,white);Text(n+"",xx,347,22);}
                Hint("Следите за текущим процентом","Результат боя меняет прогноз","Порог второй отметки — 85 %");break;
            case "Statistics":
                Statistics(); break;
            case "DistanceChecker":
            case "DistanceMarker":
                Land(); int m=(int)(410-360*t);
                Tank(287,328,.86f,"A0C7BF");Tank(646,323,.64f+t*.68f,"CA9A84",true);
                if(key=="DistanceMarker"){
                    Box(190,169,187,55,"172 м","D8F5D0");Box(555,163,192,55,m+" м",t>.58?"7AFCFF":white);
                    Hint("Расстояние над видимыми танками","Показания меняются при движении","Цвет дистанции зависит от расстояния");
                }else{ Aim(646,295,54);Box(385,184,179,55,m+" м",cyan);
                    Hint("Наведите прицел на точку","При приближении расстояние сокращается","Дистанция указана в метрах");} break;
            case "Rancorous":
                Map();var state=g.Save();g.TranslateTransform(480,339);g.RotateTransform(-32+64*wave);
                P("B08D53",0,0,-21,-240,21,-240); L(0,0,0,-239,amber,3);
                Rect(-17,-25,34,52,night);Rect(-5,-62,10,57,mint);
                g.Restore(state);Text("10°",153,217,54,amber);Text("Ваше орудие",150,274,22);
                Hint("Сектор показывает направление вашего орудия","Поворот башни меняет направление сектора","Ширина сектора остаётся 10°");break;
            case "PenetrationMarker":
                Land();Tank(437,326,1.75f,"899F9B");
                float px=stage==0?354:stage==1?464:590,py=stage==0?302:stage==1?236:285;
                string pc=Step(mint,amber,red);Aim(px,py,46,pc);
                Box(309,93,342,59,Step("Пробитие   92 %","Пробитие   48 %","Рикошет"),pc);
                Hint("Высокая вероятность пробития","Оценка меняется в точке прицеливания","Угол встречи грозит рикошетом");break;
            case "Reticle":
                Land();Tank(440,331,1.08f,"A0B1B6");Aim(x,251+34*(float)Math.Cos(6.28*t),50);
                for(int i=1;i<=5;i++)Dot(x-13*i,251+34*(float)Math.Cos(6.28*t),6-i,violet);
                Hint("Начните движение прицела","Положение на экране обновляется чаще","Механика выстрела остаётся прежней");break;
            case "Dispersion":
                Land();Tank(455,318,1.2f,"A2AEAF");
                Dot(480,266,120,dim,2);Aim(480,266,stage==0?120:stage==1?120-p*36:84);
                Text(stage==0?"100 %":"70 %",743,163,43,mint);
                Hint("Обычный размер круга","Мод уменьшает отображаемый диаметр","Фактический разброс не меняется"); break;
            case "GunHighlight":
            case "InstantCameraSwitch":
                Land();
                bool switcher=key=="InstantCameraSwitch",leftGun=stage!=1;
                float shift=switcher?(leftGun?83:-83):0;
                for(int i=0;i<2;i++) {
                    float barrel=397+166*i+shift;
                    bool active=i==(leftGun?0:1);
                    P("526875",barrel-48,416,barrel-14,256,barrel+14,256,barrel+48,416);
                    P("364A5C",barrel-44,416,barrel-14,256,barrel-1,256,barrel-12,416);
                    Rect(barrel-20,235,40,42,"8595A2");
                    if(active && stage!=0 && u<.24f)Dot(barrel+(switcher?0:0),229,44*(.28f-u),amber);
                    if(!switcher){
                        Rect(barrel-67,373,134,40,night);
                        Text(active?"Готов":"Зарядка",barrel,393,21,active?mint:dim);
                        Rect(barrel-57,407,active?114:69,4,active?mint:amber);
                    }
                }
                Aim(480,179,34);
                if(switcher)Hint("Камера у первого ствола","После выстрела камера переходит ко второму","При смене ствола центр смещается сразу");
                else Hint("Подсветка показывает готовый ствол","После выстрела готов второй ствол","Индикатор меняется вместе с готовностью");
                break;
            case "LoadInfo":
                Land();Aim(480,267,55);
                for(int i=0;i<4;i++){ float ix=392+i*49;Rect(ix,356,28,44,i<2||stage==2?amber:line,3);P(i<2||stage==2?amber:line,ix,356,ix+14,337,ix+28,356); }
                if(stage==1)Text("Нехватка боеприпасов!!!",480,144,42+3*(float)Math.Sin(u*16), "FF7647");
                Hint("В магазине осталось два снаряда","При начале перезарядки появится предупреждение","После пополнения магазин снова полный");break;
            case "CommanderCamera":
                Land();Tank(446,326,1.65f-wave*1.1f,"ABC2B7");
                for(int i=0;i<15;i++)Rect(270+i*28,111,20,10,i<=wave*14?mint:line);
                Text("15 ступеней",480,165,27);
                Hint("Начните отдалять камеру","Выберите удобную дистанцию","Приблизьте камеру обратно");break;
            case "EloCalc":
                Rect(110,100,740,290,panel);
                Text("Укрепрайон",480,146,29,dim);Text("GF1R3",279,213,34,mint);Text("Соперник",667,213,34,red);
                Text("1 500",279,263,38);Text("1 500",667,263,38);Text("×",480,247,42,dim);
                if(stage>0){
                    Text(stage==1?"+ 8":"− 8",279,336,39,stage==1?mint:red);
                    Text(stage==1?"− 8":"+ 8",667,336,39,stage==1?red:mint);
                }
                Hint("Сравните рейтинги кланов","Пример изменения рейтинга при победе","Пример изменения рейтинга при поражении");break;
            case "TournamentMap":
            case "WotGuesser":
                Map();
                if(key=="TournamentMap"){
                    for(int i=0;i<2;i++){
                        float xx=i==0?339:634, yy=i==0?329:161;
                        string cc=i==0?mint:red;
                        Dot(xx,yy,37,cc,3);Text((i+1).ToString(),xx,yy,29,cc);
                        if(stage>0)for(int j=0;j<4;j++)Dot(xx-32+j*22,yy+(i==0?-62:61),7,cc);
                    }
                    Hint("В турнирной комнате видны обе базы","Цветные точки показывают места старта","Согласуйте разъезд до начала боя");
                }else {
                    if(stage==0){Land(); Tank(385,319,1.3f,"A5B6C7");}
                    else {Dot(383,203,12,amber);Dot(383,203,23,amber,2);Pointer(384,208);
                      if(stage==2){L(383,203,451,259,white,3);Dot(451,259,12,mint);Box(722,208,206,57,"Ответ",mint);}}
                    Hint("Запомните местность на снимке","Отметьте точку съёмки на миникарте","Сравните свою отметку с правильной"); }
                break;
            case "Loot":
                Rect(149,88,662,319,panel);
                for(int i=0;i<3;i++){
                    float y=147+i*97;
                    Rect(186,y-29,60,58,night);Rect(200,y-11,32,28,amber,1);Rect(196,y-16,40,7,amber,1);Rect(212,y-16,7,33,night,1);
                    Text(new[]{"Питомец","Боевой поход","Боевой пропуск"}[i],279,y,27,white,true,true);
                    if(i<stage || (i==stage && u>.25)) Text("Получено",668,y,25,mint);
                    else Text("Доступно",668,y,25,dim);
                }
                Hint("Мод забирает доступные награды питомца","Собирает награды «Боевого похода»","В Боевом пропуске расходуются ваучеры");break;
            default: throw new InvalidDataException(key);
        }
    }

    static void Render(string name,string title,string ffmpeg)
    {
        string key=name.TrimStart('_').Split('_')[1];
        string target="previews/"+name+".gif";
        var cmd=new ProcessStartInfo(ffmpeg, "-y -loglevel error -f rawvideo -pix_fmt bgra -s 960x540 -r 12 -i pipe:0 -filter_complex \"split[a][b];[a]palettegen=stats_mode=diff:max_colors=192[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle\" -loop 0 "+target){
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true
        };
        using(var proc=Process.Start(cmd))
        using(var image=new Bitmap(W,H,PixelFormat.Format32bppArgb))
        {
            var raw=new byte[W*H*4];
            using(var output=proc.StandardInput.BaseStream)
            for(int i=0;i<N;i++){
                t=i/(float)N;
                stage=i/24;u=(i%24)/23f;wave=(float)(.5-.5*Math.Cos(Math.PI*2*t));
                using(g=Graphics.FromImage(image)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.Clear(C(night));
                    using(var fill=new LinearGradientBrush(new Rectangle(0,0,W,419),C("26243F"),C("142630"),22f))g.FillRectangle(fill,0,0,W,419);
                    for(int k=0;k<960;k+=40)L(k,73,k,418,"243147",1);
                    for(int k=75;k<419;k+=40)L(0,k,960,k,"243147",1);
                    Rect(0,0,960,72,night,0);
                    Rect(32,23,5,28,mint);Text(title,56,35,28,white,true,true);
                    Text("0"+(stage+1)+"   /   03",864,35,22,violet);
                    Scene(key);
                }
                if(i==42)using(var still=new Bitmap(image,320,180))still.Save("previews/mods/"+name+".png",ImageFormat.Png);
                var bits=image.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,image.PixelFormat);
                try {Marshal.Copy(bits.Scan0,raw,0,raw.Length);}
                finally{image.UnlockBits(bits);}
                output.Write(raw,0,raw.Length);
            }
            proc.WaitForExit();
            if(proc.ExitCode!=0 || new FileInfo(target).Length>12*1024*1024)throw new IOException(name);
        }
        Console.WriteLine("OK "+target);
    }

    static void Main(string[] args)
    {
        Directory.CreateDirectory("previews/mods");
        var mods=new JavaScriptSerializer().Deserialize<Dictionary<string,string[]>>(File.ReadAllText("catalog/mods.json"));
        foreach(var pair in mods)
            if(pair.Value[3]!="3D-объекты" && (args.Length==1 || args[1]==pair.Key))
                Render(pair.Key,pair.Value[1],args[0]);
    }
}
