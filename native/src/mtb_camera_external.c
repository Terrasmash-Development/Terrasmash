// SPDX-License-Identifier: GPL-3.0-or-later
/* Native external subjects, v2.37, included by mtb_core.c. Separate static pool: never use Camera_80029044/290D4.
 * Zoom, union and smoothing stay in the original Camera_8002B3D4. This file only decides which
 * Terraria pieces may be linked, and it does not raise the original max-depth view to fit them.
 * Diagnostic 5 still means the predicted footprint left the engineering envelope. */
extern CmSubject *cm_804D6460,*cm_804D6468;
void mtbref_reset(void);
int mtbref_predict(const Camera*,const CameraUnkGlobals*,CmSubject*,Camera*);
int mtbref_step(const Camera*,const CameraUnkGlobals*,CmSubject*,Camera*);
static struct {
    MtbCameraExternalFrame pending;
    MtbCameraExternalPiece pieces[MTB_CAMERA_EXTERNAL_PIECES];
    CmSubject nodes[MTB_CAMERA_EXTERNAL_MAX];
    uint32_t ids[MTB_CAMERA_EXTERNAL_MAX], generations[MTB_CAMERA_EXTERNAL_MAX];
    int count,nodes_n,linked,armed;
    CmSubject* old_tail;
    Camera reference_camera;
    MtbCameraExternalState cache;
} s_ce;

/* Read-only diagnostics for the development oracle; not exported as part of the ABI. */
void mtbi_ce_context(void** p,size_t* size) { *p=&s_ce; *size=sizeof s_ce; }
int mtbi_ce_reference_probe(Camera* out) { return mtbref_step(mtbx_game_camera(),&cm_803BCCA0,cm_804D6460,out); }

static int ce_footprint(const Camera* cam,float aspect,float* o)
{
    /* Same perspective projection as the CObj, intersected with the Terraria z=0 world plane.
     * Only STANDARD/FD context is accepted by the host; singular/behind-plane rays are invalid. */
    double dx=cam->transform.interest.x-cam->transform.position.x;
    double dy=cam->transform.interest.y-cam->transform.position.y;
    double dz=cam->transform.interest.z-cam->transform.position.z;
    double len=sqrt(dx*dx+dy*dy+dz*dz), rlen=sqrt(dx*dx+dz*dz);
    double fx,fy,fz,rx,rz,ux,uy,uz,t;
    int x,y;
    if(!(len>1e-6&&rlen>1e-6&&aspect>0&&cam->transform.position.z>0)) return 0;
    fx=dx/len;fy=dy/len;fz=dz/len;rx=-fz/(rlen/len);rz=fx/(rlen/len);
    ux=-fy*rz;uy=fx*rz-fz*rx;uz=fy*rx;
    t=tan((double)cam->transform.fov*0.008726646259971648);
    if(!isfinite(t)||t<=0) return 0;
    o[0]=o[1]=INFINITY;o[2]=o[3]=-INFINITY;
    for(x=-1;x<=1;x+=2) for(y=-1;y<=1;y+=2) {
        double vx=fx+x*t*aspect*rx+y*t*ux;
        double vy=fy+y*t*uy;
        double vz=fz+x*t*aspect*rz+y*t*uz;
        double d,px,py;
        if(vz>=-1e-5) return 0;
        d=-cam->transform.position.z/vz;
        px=cam->transform.position.x+cam->translation.x+d*vx;
        py=cam->transform.position.y+cam->translation.y+d*vy;
        if(!isfinite(px)||!isfinite(py)||fabs(px)>=50000||fabs(py)>=50000) return 0;
        if(px<o[0])o[0]=(float)px;if(py<o[1])o[1]=(float)py;
        if(px>o[2])o[2]=(float)px;if(py>o[3])o[3]=(float)py;
    }
    return 1;
}

static int ce_hits(float l,float b,float r,float t,const float* ref)
{
    return r>=ref[0]&&l<=ref[2]&&t>=ref[1]&&b<=ref[3];
}

static void ce_forget_identity(void)
{
    memset(s_ce.nodes,0,sizeof s_ce.nodes);
    memset(s_ce.ids,0,sizeof s_ce.ids);
    memset(s_ce.generations,0,sizeof s_ce.generations);
    s_ce.nodes_n=0;
    mtbref_reset();
}

int32_t mtbi_ce_set(const MtbCameraExternalFrame* f,const MtbCameraExternalPiece* p,int32_t count)
{
    uint32_t id[MTB_CAMERA_EXTERNAL_MAX],gen[MTB_CAMERA_EXTERNAL_MAX];
    int i,j,n=0;
    if(s_state!=ST_FIGHTER||!s_have_cam) return MTB_E_STATE;
    if(!f||f->size!=sizeof *f||f->abi!=MTB_CAMERA_EXTERNAL_ABI||f->frame!=(uint32_t)s_frame||
       f->flags!=MTB_CAMERA_EXTERNAL_COMBAT||f->reserved||!f->epoch||!f->origin_revision||
       !finite2(f->max_view_width,f->max_view_height)||f->max_view_width<=0||f->max_view_height<=0||
       f->max_view_width>=50000||f->max_view_height>=50000||count<0||count>MTB_CAMERA_EXTERNAL_PIECES||(count&&!p)) return MTB_E_ARG;
    for(i=0;i<count;i++) {
        if(!p[i].id||!p[i].generation||!finite2(p[i].left,p[i].bottom)||!finite2(p[i].right,p[i].top)||
           p[i].left>p[i].right||p[i].bottom>p[i].top||p[i].left<=-50000||p[i].bottom<=-50000||
           p[i].right>=50000||p[i].top>=50000) return MTB_E_ARG;
        for(j=0;j<n;j++) if(id[j]==p[i].id) { if(gen[j]!=p[i].generation)return MTB_E_ARG;break; }
        if(j==n) { if(n==MTB_CAMERA_EXTERNAL_MAX)return MTB_E_ARG;id[n]=p[i].id;gen[n++]=p[i].generation; }
    }
    /* Epoch and origin are session boundaries. Drop smoothed extents with the ids, or the next
     * family that lands on the same slot keeps the previous lerp. */
    if(s_ce.armed&&(s_ce.pending.epoch!=f->epoch||s_ce.pending.origin_revision!=f->origin_revision))
        ce_forget_identity();
    s_ce.pending=*f;
    if(count)memcpy(s_ce.pieces,p,count*sizeof *p);
    s_ce.count=count;s_ce.armed=1;
    return MTB_OK;
}

int32_t mtbi_ce_clear(void)
{
    if(s_ce.linked)return MTB_E_STATE;
    if(s_ce.armed||s_ce.cache.abi) { memset(&s_ce,0,sizeof s_ce);mtbref_reset(); }
    return MTB_OK;
}
int32_t mtbi_ce_read(MtbCameraExternalState* o)
{
    if(!o||o->size!=sizeof *o)return MTB_E_ARG;
    *o=s_ce.cache;o->size=sizeof *o;o->abi=MTB_CAMERA_EXTERNAL_ABI;
    return MTB_OK;
}

void mtbx_external_camera_before(void* gobj)
{
    /* 7: a piece intersects the field but cannot fit in the original max view, so the family is not linked.
     * 8: the family is linked from the pieces that fit; at least one piece was dropped. */
    typedef struct { uint32_t id,gen; float box[4]; int fit,far,unfit,have; } CeFam;
    Camera* live=mtbx_game_camera();
    float maxdepth, halfwidth,halfheight,max_w,max_h,aspect=1.2173333F;
    CeFam fam[MTB_CAMERA_EXTERNAL_MAX];
    int slot_of[MTB_CAMERA_EXTERNAL_MAX],cold_of[MTB_CAMERA_EXTERNAL_MAX];
    unsigned char taken[MTB_CAMERA_EXTERNAL_MAX];
    int i,j,nf=0,linked_n=0,excluded_n=0,coverage=0;
    CmSubject* p;
    (void)gobj;
    if(!s_ce.armed)return; /* OFF has zero extra writes/calls. */
    memset(&s_ce.cache,0,sizeof s_ce.cache);
    s_ce.cache.size=sizeof s_ce.cache;s_ce.cache.abi=MTB_CAMERA_EXTERNAL_ABI;
    s_ce.cache.frame=s_frame+1;s_ce.cache.origin_revision=s_ce.pending.origin_revision;
    s_ce.cache.host_tick=s_ce.pending.host_tick;s_ce.cache.epoch=s_ce.pending.epoch;
    if(s_ce.pending.frame!=(uint32_t)s_frame||live->mode!=CAMERA_STANDARD) {
        s_ce.cache.diagnostic=1;return; /* a stale frame never repeats geometry; BOSS_INTRO is not this bridge */
    }
    for(p=cm_804D6460;p;p=p->next) if(++s_ce.cache.original_subjects>70) {s_ce.cache.diagnostic=2;return;}
    if(!mtbref_step(live,&cm_803BCCA0,cm_804D6460,&s_ce.reference_camera)) {s_ce.cache.diagnostic=3;return;}
    if(live->gobj&&live->gobj->hsd_obj)aspect=((HSD_CObj*)live->gobj->hsd_obj)->projection_param.perspective.aspect;
    s_ce.cache.limits[0]=Stage_GetCamBoundsLeftOffset();s_ce.cache.limits[1]=Stage_GetCamBoundsBottomOffset();
    s_ce.cache.limits[2]=Stage_GetCamBoundsRightOffset();s_ce.cache.limits[3]=Stage_GetCamBoundsTopOffset();
    s_ce.cache.limits[4]=Stage_GetCamZoomRate();s_ce.cache.limits[5]=Stage_GetCamMaxDepth();
    /* Original max-depth window only. pending.max_view_* is the host's minimum-zoom window and must not
     * enlarge this envelope: a larger host window cannot make Camera_8002B3D4 zoom out past max depth. */
    maxdepth=s_ce.cache.limits[5];
    halfheight=maxdepth*tanf(s_ce.reference_camera.transform.fov*0.00872664626F);
    halfwidth=halfheight*aspect;
    if(!isfinite(halfwidth)||!isfinite(halfheight)||halfwidth<=0||halfheight<=0) {s_ce.cache.diagnostic=4;return;}
    max_w=halfwidth*2.f;max_h=halfheight*2.f;
    s_ce.cache.reference[0]=s_ce.cache.limits[0]-halfwidth;
    s_ce.cache.reference[1]=s_ce.cache.limits[1]-halfheight;
    s_ce.cache.reference[2]=s_ce.cache.limits[2]+halfwidth;
    s_ce.cache.reference[3]=s_ce.cache.limits[3]+halfheight;
    for(i=0;i<s_ce.count;i++) {
        MtbCameraExternalPiece* a=&s_ce.pieces[i];
        float pw=a->right-a->left, ph=a->top-a->bottom;
        int fits=pw<=max_w+0.001f&&ph<=max_h+0.001f;
        int in_field=ce_hits(a->left,a->bottom,a->right,a->top,s_ce.cache.reference);
        for(j=0;j<nf;j++) if(fam[j].id==a->id) break;
        if(j==nf) {
            memset(&fam[nf],0,sizeof fam[nf]);
            fam[nf].id=a->id;fam[nf].gen=a->generation;nf++;
        }
        /* A piece that misses the reference is far. A piece that meets the reference but is
         * larger than the original max-depth window cannot be linked and must not stretch it. */
        if(!in_field) fam[j].far++;
        else if(!fits) fam[j].unfit++;
    }
    /* Keep the nearest fitting pieces. Two pieces can each fit and both meet the reference while
     * their union is wider than the original window; the farther one is dropped, not zoomed in. */
    for(j=0;j<nf;j++) {
        int cand[MTB_CAMERA_EXTERNAL_PIECES];
        int nc=0,a,b,k;
        for(i=0;i<s_ce.count;i++) {
            MtbCameraExternalPiece* pce=&s_ce.pieces[i];
            float pw,ph;
            if(pce->id!=fam[j].id) continue;
            pw=pce->right-pce->left; ph=pce->top-pce->bottom;
            if(!ce_hits(pce->left,pce->bottom,pce->right,pce->top,s_ce.cache.reference)) continue;
            if(!(pw<=max_w+0.001f&&ph<=max_h+0.001f)) continue;
            cand[nc++]=i;
        }
        for(a=1;a<nc;a++) {
            int v=cand[a];
            float cx=(s_ce.pieces[v].left+s_ce.pieces[v].right)*0.5f;
            float cy=(s_ce.pieces[v].bottom+s_ce.pieces[v].top)*0.5f;
            float d=cx*cx+cy*cy;
            b=a;
            while(b>0) {
                int u=cand[b-1];
                float ux=(s_ce.pieces[u].left+s_ce.pieces[u].right)*0.5f;
                float uy=(s_ce.pieces[u].bottom+s_ce.pieces[u].top)*0.5f;
                if(ux*ux+uy*uy<=d) break;
                cand[b]=u; b--;
            }
            cand[b]=v;
        }
        for(k=0;k<nc;k++) {
            MtbCameraExternalPiece* pce=&s_ce.pieces[cand[k]];
            float l,bot,r,t;
            if(!fam[j].have) { l=pce->left; bot=pce->bottom; r=pce->right; t=pce->top; }
            else {
                l=pce->left<fam[j].box[0]?pce->left:fam[j].box[0];
                bot=pce->bottom<fam[j].box[1]?pce->bottom:fam[j].box[1];
                r=pce->right>fam[j].box[2]?pce->right:fam[j].box[2];
                t=pce->top>fam[j].box[3]?pce->top:fam[j].box[3];
            }
            if((r-l)<=max_w+0.001f&&(t-bot)<=max_h+0.001f) {
                fam[j].box[0]=l;fam[j].box[1]=bot;fam[j].box[2]=r;fam[j].box[3]=t;
                fam[j].have=1;fam[j].fit++;
            } else fam[j].unfit++;
        }
    }
    /* Stable slots: a family keeps its node while its id and generation stay, even if an earlier
     * family leaves. A generation change reuses the id's slot but cold-starts the extent. */
    memset(taken,0,sizeof taken);
    for(j=0;j<nf;j++) {
        slot_of[j]=-1;cold_of[j]=0;
        for(i=0;i<MTB_CAMERA_EXTERNAL_MAX;i++) if(s_ce.ids[i]==fam[j].id&&s_ce.generations[i]==fam[j].gen) {
            slot_of[j]=i;taken[i]=1;break;
        }
    }
    for(j=0;j<nf;j++) if(slot_of[j]<0) {
        for(i=0;i<MTB_CAMERA_EXTERNAL_MAX;i++) if(!taken[i]&&s_ce.ids[i]==fam[j].id) {
            slot_of[j]=i;cold_of[j]=1;taken[i]=1;break;
        }
    }
    for(j=0;j<nf;j++) if(slot_of[j]<0) {
        for(i=0;i<MTB_CAMERA_EXTERNAL_MAX;i++) if(!taken[i]) {
            slot_of[j]=i;cold_of[j]=1;taken[i]=1;break;
        }
    }
    for(i=0;i<MTB_CAMERA_EXTERNAL_MAX;i++) if(!taken[i]) {
        s_ce.ids[i]=0;s_ce.generations[i]=0;
        memset(&s_ce.nodes[i],0,sizeof s_ce.nodes[i]);
    }
    s_ce.old_tail=cm_804D6468;
    for(j=0;j<nf;j++) {
        CmSubject old;
        int slot=slot_of[j], cold=cold_of[j], include=fam[j].fit>0;
        if(slot<0) {
            if(linked_n) {
                if(s_ce.old_tail)s_ce.old_tail->next=NULL;else cm_804D6460=NULL;
                cm_804D6468=s_ce.old_tail;
            }
            s_ce.linked=0;s_ce.cache.diagnostic=2;s_ce.cache.submitted_families=nf;
            s_ce.cache.included_families=0;s_ce.cache.excluded_families=nf;return;
        }
        old=s_ce.nodes[slot];
        p=&s_ce.nodes[slot];
        Camera_80028F5C(p,CmSubjectState_Active); /* Active, so the Auto 600-frame timer does not run. */
        s_ce.ids[slot]=fam[j].id;s_ce.generations[slot]=fam[j].gen;
        if(!include) {
            excluded_n++;
            if(!cold) p->ext=old.ext;
            if(fam[j].unfit) coverage=coverage==8?8:7;
            continue;
        }
        p->pos.x=p->bone_pos.x=(fam[j].box[0]+fam[j].box[2])*0.5F;
        p->pos.y=p->bone_pos.y=(fam[j].box[1]+fam[j].box[3])*0.5F;
        p->facing_dir=1.0F;
        p->target_ext.h.x=fam[j].box[0]-p->pos.x;p->target_ext.h.y=fam[j].box[2]-p->pos.x;
        p->target_ext.v.x=fam[j].box[3]-p->pos.y;p->target_ext.v.y=fam[j].box[1]-p->pos.y;p->target_ext.v.z=0;
        p->ext=cold?p->target_ext:old.ext;
        p->prev=cm_804D6468;p->next=NULL;
        if(cm_804D6468)cm_804D6468->next=p;else cm_804D6460=p;
        cm_804D6468=p;linked_n++;
        if(fam[j].far||fam[j].unfit) coverage=8;
    }
    s_ce.cache.submitted_families=nf;
    s_ce.cache.included_families=linked_n;
    s_ce.cache.excluded_families=excluded_n;
    s_ce.nodes_n=nf;s_ce.linked=linked_n!=0;
    {
        Camera prediction;
        int valid=mtbref_predict(live,&cm_803BCCA0,cm_804D6460,&prediction)&&
            ce_footprint(&prediction,aspect,s_ce.cache.native_view)&&
            s_ce.cache.native_view[0]>=s_ce.cache.reference[0]&&s_ce.cache.native_view[1]>=s_ce.cache.reference[1]&&
            s_ce.cache.native_view[2]<=s_ce.cache.reference[2]&&s_ce.cache.native_view[3]<=s_ce.cache.reference[3];
        if(!valid) {
            if(s_ce.linked) {
                if(s_ce.old_tail)s_ce.old_tail->next=NULL;else cm_804D6460=NULL;
                cm_804D6468=s_ce.old_tail;s_ce.linked=0;
            }
            s_ce.cache.included_families=0;s_ce.cache.excluded_families=nf;s_ce.cache.diagnostic=5;
            return; /* footprint left the envelope; this is not a body-fit result */
        }
    }
    s_ce.cache.validity=1;
    if(coverage)s_ce.cache.diagnostic=coverage;
}

void mtbx_external_camera_after(void)
{
    Camera* live;
    float aspect;
    if(!s_ce.armed)return;
    if(s_ce.linked) {
        if(s_ce.old_tail)s_ce.old_tail->next=NULL;else cm_804D6460=NULL;
        cm_804D6468=s_ce.old_tail;s_ce.linked=0;
    }
    if(!s_ce.cache.validity)return;
    live=mtbx_game_camera();aspect=((HSD_CObj*)live->gobj->hsd_obj)->projection_param.perspective.aspect;
    if(!ce_footprint(live,aspect,s_ce.cache.native_view)||
       s_ce.cache.native_view[0]<s_ce.cache.reference[0]||s_ce.cache.native_view[1]<s_ce.cache.reference[1]||
       s_ce.cache.native_view[2]>s_ce.cache.reference[2]||s_ce.cache.native_view[3]>s_ce.cache.reference[3]) {
        s_ce.cache.validity=0;s_ce.cache.diagnostic=5;
    }
}
/* Private, non-exported helpers addressed by the development host using nm RVAs. */
uint32_t mtbi_ce_camera_bytes(void) {return sizeof(Camera);}
void mtbi_ce_camera_copy(void* out) {memcpy(out,mtbx_game_camera(),sizeof(Camera));}

int mtbi_ce_prediction_probe(Camera* out) { return mtbref_predict(mtbx_game_camera(),&cm_803BCCA0,cm_804D6460,out); }
void mtbi_ce_host_view(const MtbHostView* v)
{
    if(!s_ce.armed||s_ce.cache.frame!=(uint32_t)s_frame||!(s_ce.cache.validity&1))return;
    if(v->mode==1&&v->left>=s_ce.cache.reference[0]&&v->bottom>=s_ce.cache.reference[1]&&
       v->right<=s_ce.cache.reference[2]&&v->top<=s_ce.cache.reference[3])s_ce.cache.validity|=2;
    else {s_ce.cache.validity&=1;s_ce.cache.diagnostic=6;}
}
