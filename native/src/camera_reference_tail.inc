// SPDX-License-Identifier: GPL-3.0-or-later

#include <string.h>
#include <melee/ft/fighter.h>
#include <melee/ft/types.h>
#include "mtb.h"

/* Independent STANDARD context. It receives existing subjects as input, never external subjects.
 * The original functions above are namespace copies of the port's camera.c, not a host framing formula.
 * No game GObj is created, allocated or freed by this context. Its history lives in rollback BSS. */
static CmSubject s_ref_subjects[70+MTB_CAMERA_EXTERNAL_MAX];
static CmSubject* s_ref_original[70+MTB_CAMERA_EXTERNAL_MAX];
static int s_ref_n, s_ref_ready;

__asm__(".section .mld$RREFA,\"dw\"\n.globl __mtbref_data_begin\n__mtbref_data_begin:\n.byte 0\n"
        ".section .mld$RREFZ,\"dw\"\n.globl __mtbref_data_end\n__mtbref_data_end:\n.byte 0\n"
        ".section .mlb$RREFA,\"bw\"\n.globl __mtbref_bss_begin\n__mtbref_bss_begin:\n.space 1\n"
        ".section .mlb$RREFZ,\"bw\"\n.globl __mtbref_bss_end\n__mtbref_bss_end:\n.space 1\n.text\n");
extern unsigned char __mtbref_data_begin[],__mtbref_data_end[],__mtbref_bss_begin[],__mtbref_bss_end[];

CmSubject* mtbref_ftLib_GetCameraSubject(HSD_GObj* gobj)
{
    CmSubject* p=GET_FIGHTER(gobj)->x890_cameraBox;
    int i;
    for(i=0;i<s_ref_n;i++) if(s_ref_original[i]==p) return &s_ref_subjects[i];
    return NULL;
}
/* Camera_UpdateQuakes retires the reference camera's own pointer; it must not free the live object's owner. */
void mtbref_HSD_GObjFree(HSD_GObj* gobj) { (void)gobj; }

void mtbref_reset(void) { s_ref_ready=0; s_ref_n=0; }
int mtbref_step(const Camera* live, const CameraUnkGlobals* parameters, CmSubject* head, Camera* out)
{
    CmSubject* p;
    int n=0,i;
    if(live->mode!=CAMERA_STANDARD) return 0;
    cm_803BCCA0=*parameters;
    for(p=head;p;p=p->next) {
        if(n>=70+MTB_CAMERA_EXTERNAL_MAX) return 0;
        s_ref_original[n]=p;
        s_ref_subjects[n]=*p;
        n++;
    }
    s_ref_n=n;
    for(i=0;i<n;i++) {
        s_ref_subjects[i].prev=i?&s_ref_subjects[i-1]:NULL;
        s_ref_subjects[i].next=i+1<n?&s_ref_subjects[i+1]:NULL;
    }
    cm_804D6460=n?&s_ref_subjects[0]:NULL;
    cm_804D6468=n?&s_ref_subjects[n-1]:NULL;
    if(!s_ref_ready) { game_camera=*live; s_ref_ready=1; }
    /* Geometry and stage are frame inputs; transform/history never come back from a boss-adjusted camera. */
    game_camera.gobj=live->gobj;
    game_camera.quake_gobj=live->quake_gobj;
    game_camera.quake_offset=live->quake_offset;
    game_camera.quake_scale=live->quake_scale;
    memcpy(game_camera.quakes,live->quakes,sizeof game_camera.quakes);
    memcpy(game_camera.quake_frames_left,live->quake_frames_left,sizeof game_camera.quake_frames_left);
    Camera_8002B3D4(NULL);
    *out=game_camera;
    return 1;
}

/* A prediction uses the LIVE history, but restores EVERY byte in the separate camera namespace.
 * It never advances the independent reference history; no original-state save/restore is needed. */
int mtbref_predict(const Camera* live,const CameraUnkGlobals* parameters,CmSubject* head,Camera* out)
{
    size_t dl=__mtbref_data_end-__mtbref_data_begin,bl=__mtbref_bss_end-__mtbref_bss_begin;
    int result;
    if(dl>4096||bl>32768)return 0; /* bounded stack budget, checked against the linked section markers */
    {
        unsigned char saved_data[dl],saved_bss[bl];
        memcpy(saved_data,__mtbref_data_begin,dl);memcpy(saved_bss,__mtbref_bss_begin,bl);
        s_ref_ready=0;
        result=mtbref_step(live,parameters,head,out);
        memcpy(__mtbref_data_begin,saved_data,dl);memcpy(__mtbref_bss_begin,saved_bss,bl);
    }
    return result;
}
