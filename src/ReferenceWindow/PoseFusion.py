"""Robust camera trajectory reconstruction for measured video intervals.

Pose coordinates are in a common scene frame. The only inputs to the solver are
image/scene correspondences, incremental image tracks and the analysis clock.
No key or trajectory from a gameplay tape is accepted.
"""
from dataclasses import dataclass
import numpy as np
from scipy.linalg import solveh_banded

def short_arc(degrees):
    return (degrees+180.)%360.-180.

def retain_angle_holds(frames, angles, support, times, smoothed, resolution=.5, *,
                       resolve_edges=False):
    """Preserve the duration of stable runs during rate conversion.

    Use exact holds from the source denoiser. Restore only supported intervals
    where smoothing leaked less than one angular resolution across an edge.
    Optionally estimate the fractional time of a stop from two successive
    displacements outside the hold. Pass a boolean per frame to require
    independent confirmation at each edge. Keep observation times fixed.
    """
    frames, angles, support, times, smoothed = (
        np.asarray(a, dtype=float) for a in (frames,angles,support,times,smoothed))
    if (any(a.ndim!=1 or not np.all(np.isfinite(a)) for a in (frames,angles,support,times,smoothed))
            or len(frames)!=len(angles) or len(support)!=len(angles) or len(times)!=len(smoothed)
            or np.any(np.diff(frames)<=0) or np.any(np.diff(times)<=0)
            or not np.isfinite(resolution) or resolution<=0 or np.any((support<0)|(support>1))):
        raise ValueError("Invalid angle samples")
    out=smoothed.copy()
    confirmed=np.asarray(resolve_edges)
    if confirmed.dtype!=np.bool_ or confirmed.shape not in ((),frames.shape):
        raise ValueError("Expected a boolean or a mask on the source clock")
    trusted=support>=.4
    verified=trusted & confirmed
    stable=trusted[:-1]&trusted[1:]&(np.diff(angles)==0)
    edges=np.flatnonzero(np.diff(np.r_[False,stable,False]))

    def resolve(edge,direction):
        near=edge+direction
        far=near+direction
        if not 0<=far<len(frames) or not (verified[edge] and verified[near] and verified[far]):
            return
        gap=frames[near]-frames[edge]
        displacement=angles[near]-angles[edge]
        travel=(angles[far]-angles[near])*gap/(frames[far]-frames[near])
        if travel*displacement<=0 or abs(travel)<=max(resolution,abs(displacement)):
            return
        # The outer rate covers the residual angle in a fraction of a
        # frame. Bound the estimated change time to half a sample.
        fraction=max(.5,displacement/travel)
        begin,end=sorted((frames[near],frames[edge]))
        i=np.searchsorted(times,begin,side='right')
        j=np.searchsorted(times,end)
        if j<=i or begin<times[0] or end>times[-1]:
            return
        distance=(times[i:j]-frames[edge])/gap
        weight=np.clip(1-(1-distance)/fraction,0.,1.)
        outer=np.interp(frames[near],times,smoothed)-angles[edge]
        if outer*displacement<=0 or abs(outer-displacement)>resolution:
            return
        estimate=angles[edge]+weight*outer
        out[i:j]=np.clip(estimate,smoothed[i:j]-resolution,smoothed[i:j]+resolution)

    for first,last in edges.reshape(-1,2):
        if last-first<4:
            continue
        start=np.searchsorted(times,frames[first])
        stop=np.searchsorted(times,frames[last],side="right")
        if start<stop and np.max(np.abs(out[start:stop]-angles[first]))<=resolution:
            out[start:stop]=angles[first]
            resolve(first,-1)
            resolve(last,1)
    return out

def align_quiet_views(angles, depth, fps=30., resolution=.5):
    """Keep the measured turn during a still view between noisy landmarks.

    Angles are continuous yaw and pitch in degrees, in a single scene.
    Each depth row contains support and the two angles since the preceding
    frame. Resolution is the minimum significant correction, in degrees.
    The first row cannot link the scene to an earlier interval.
    """
    result=np.array(angles,dtype=float,copy=True)
    depth=np.asarray(depth,dtype=float)
    if (not np.isfinite(fps) or fps<=0 or not np.isfinite(resolution) or resolution<0
            or result.ndim!=2 or result.shape[1]!=2
            or depth.shape!=(len(result),3) or not np.isfinite(result).all()
            or not np.isfinite(depth).all() or np.any((depth[:,0]<0)|(depth[:,0]>1))):
        raise ValueError("Invalid quiet view measurements")
    still=(depth[1:,0]>=.82)&(np.linalg.norm(depth[1:,1:],axis=1)*fps<=2.7)
    boundaries=np.flatnonzero(np.diff(np.r_[False,still,False]))
    for a,b in boundaries.reshape(-1,2):
        if (b-a)<fps*.25:
            continue
        observed=np.vstack((np.zeros(2),np.cumsum(depth[a+1:b+1,1:],axis=0)))
        # Reject slow intentional turns and conflicts with the world fit.
        if np.linalg.norm(np.ptp(observed,axis=0))>.5:
            continue
        section=result[a:b+1]
        offsets=section-observed
        if np.linalg.norm(np.ptp(offsets,axis=0))>2:
            continue
        centre=np.median(offsets,axis=0)
        if np.linalg.norm(offsets-centre,axis=1).max()>resolution:
            section[:]=centre+observed
    return result

def angular_guide(motion, depth, turns=()):
    """Refine camera-space increments without introducing position fixes.

    Depth rows are support, yaw, pitch, one per frame. A turn is an observed
    rotation from two registered views in the same component, with start and
    end frame, yaw, pitch and confidence. Neither source may span a cut.
    """
    result = np.array(motion, dtype=float, copy=True)
    depth = np.asarray(depth, dtype=float)
    if (result.ndim != 2 or result.shape[1] != 2 or depth.shape != (len(result), 3)
            or not np.isfinite(result).all() or not np.isfinite(depth).all()
            or np.any((depth[:, 0] < 0) | (depth[:, 0] > 1))):
        raise ValueError("Inconsistent angular guidance")
    change = depth[:, 1:] - result
    weight = np.clip((depth[:, 0] - .38) / .48, 0, 1) * .87
    # Compare only on the observed local interval. Abstain on an abrupt
    # disagreement rather than converting a zoom or a cut into a pan.
    weight[np.linalg.norm(change, axis=1) > 2] = 0
    result += change * weight[:, None]
    used = np.zeros(len(result), dtype=bool)
    for start, end, yaw, pitch, score in turns:
        if (not np.isfinite([start, end, yaw, pitch, score]).all()
                or not (0 <= start < end < len(result) and 0 <= score <= 1)
                or start != int(start) or end != int(end)):
            raise ValueError("Invalid angular interval")
        interval = slice(int(start)+1, int(end)+1)
        if used[interval].any():
            raise ValueError("Overlapping angular intervals")
        used[interval] = True
        error = short_arc(np.array([yaw, pitch]) - result[interval].sum(axis=0))
        if np.linalg.norm(error) <= 2 and score >= .25:
            # Correct total drift while retaining the intra-frame velocity
            # differences. Never spread error into another component.
            result[interval] += error * score / (end-start)
    return result

def guide_translation(poses,support,motion,fps=30.,speed=320.):
    """Use local depth directions inside short holes of one uncut scene.

    Poses are x,y,z,yaw-left,pitch-up in scene coordinates. Each motion row
    gives support and forward/right/down unit direction since the previous
    frame. The first row cannot link to the previous scene. Depth has no
    world scale, so constrain displacement by the two measured endpoints.
    Height, orientation and confidence are never estimated by this step.
    """
    result=np.array(poses,dtype=float,copy=True)
    weight=np.asarray(support,dtype=float)
    depth=np.asarray(motion,dtype=float)
    if (result.ndim!=2 or result.shape[1]!=5 or weight.shape!=(len(result),)
            or depth.shape!=(len(result),4) or not np.isfinite(result).all()
            or not np.isfinite(weight).all() or not np.isfinite(depth).all()
            or not np.isfinite([fps,speed]).all() or fps<=0 or speed<=0
            or np.any((weight<0)|(weight>1)) or np.any((depth[:,0]<0)|(depth[:,0]>1))
            or np.any(np.linalg.norm(depth[:,1:],axis=1)>1.001)):
        raise ValueError("Invalid depth motion")
    confidence,forward,right,down=depth[1:].T
    angles=result[:-1,3:]+.5*short_arc(np.diff(result[:,3:],axis=0))
    yaw,pitch=np.deg2rad(angles).T
    ahead=forward*np.cos(pitch)+down*np.sin(pitch)
    planar=np.hypot(ahead,right)
    direction=np.column_stack((ahead*np.cos(yaw)+right*np.sin(yaw),
                               ahead*np.sin(yaw)-right*np.cos(yaw)))
    direction/=np.maximum(planar[:,None],1e-6)
    good=(confidence>=.38)&(planar>=.65)
    anchors=np.flatnonzero(weight>=.4)
    limit=speed/fps
    for a,b in zip(anchors,anchors[1:]):
        n=b-a
        if not 3<=n<=fps:continue
        mask=good[a:b]
        ids=np.flatnonzero(mask)
        if len(ids)<.55*n or np.max(np.diff(np.r_[-1,ids,n]))>1+fps*.16:
            continue
        path=result[a:b+1,:2]
        baseline=np.diff(path,axis=0)
        total=path[-1]-path[0]
        rate=np.linalg.norm(total)/n
        if not .12*limit<rate<=limit:continue
        # Penalise cross-track velocity, allowing acceleration and changes
        # in scale along the path. Interleaved X/Y makes this a band solve.
        observed=direction[a:b]
        dx,dy=observed.T
        prior=1.
        smooth=4.
        force=24*confidence[a:b]*mask
        system=np.zeros((3,2*n))
        system[0]=prior+2*smooth
        system[0,:2]-=smooth
        system[0,-2:]-=smooth
        system[2,:-2]=-smooth
        system[0,::2]+=force*dy**2
        system[0,1::2]+=force*dx**2
        system[1,::2]=-force*dx*dy
        # Two Lagrange multipliers preserve both endpoint coordinates.
        basis=np.tile(np.eye(2),(n,1))
        fit=solveh_banded(system,np.column_stack((prior*baseline.ravel(),basis)),lower=True)
        raw,jacobian=fit[:,0],fit[:,1:]
        correction=np.linalg.solve(basis.T@jacobian,total-basis.T@raw)
        velocity=(raw+jacobian@correction).reshape(n,2)
        along=np.sum(observed*velocity,axis=1)
        if (np.any(along[mask]<-.04*limit)
                or np.max(np.linalg.norm(velocity,axis=1))>1.12*limit):
            continue
        path[1:-1]=path[0]+np.cumsum(velocity[:-1],axis=0)
    return result

@dataclass
class PoseInterval:
    first: int
    last: int
    poses: np.ndarray
    support: np.ndarray
    coverage: np.ndarray
    residual: np.ndarray

def local_steps(first, last, seeds, traces):
    """Group transported pairs by frame, keeping both tracking directions."""
    length=last-first
    delta=np.zeros((2,length,5))
    precision=np.zeros((2,length))
    if not traces.size:
        return delta,precision
    # Traces may start or end outside a requested subrange.
    ids=traces[:,0].astype(int)
    start=seeds[ids]
    forward=start[:,1]>start[:,0]
    before=np.vstack((np.zeros((1,5)),traces[:-1,2:7]))
    boundary=np.r_[True,np.diff(ids)!=0]
    # A trace may have been clipped to keep a different scene model in an
    # occluded interval. Its first surviving sample is not necessarily one
    # frame from the seed. Never interpret a jump across missing frames as
    # the velocity on re-entry.
    previous=np.r_[0,traces[:-1,1]]
    previous[boundary]=start[boundary,0]
    contiguous=(traces[:,1]-previous)==np.where(forward,1,-1)
    before[boundary]=start[boundary,2:7]
    move=traces[:,2:7]-before
    move[:,3]=short_arc(move[:,3])
    move[~forward]*=-1
    step=traces[:,1].astype(int)-first-forward.astype(int)
    valid=(step>=0)&(step<length)&contiguous
    pairs,inliers,cells,error=traces[:,7:11].T
    reliability=(np.minimum(1.,inliers/50)*np.minimum(1.,cells/14))**.5
    reliability*=np.minimum(1.,inliers/np.maximum(1,pairs)*1.5)/(1.+.7*error)
    reliability[(pairs==0)&(error==0)]=1.
    key=forward[valid].astype(int),step[valid]
    delta[key]=move[valid]
    precision[key]=reliability[valid]
    return delta,precision

def solve_band(position,weight,velocity,speed_weight,curvature):
    """Minimise weighted observations, frame deltas and second differences."""
    n=len(position)
    system=np.zeros((3,n),float)
    system[0]=weight
    right=weight*position
    system[0,:-1]+=speed_weight
    system[0,1:]+=speed_weight
    system[1,:-1]-=speed_weight
    changes=velocity*speed_weight
    right[:-1]-=changes
    right[1:]+=changes
    system[0,:-2]+=curvature
    system[0,1:-1]+=4*curvature
    system[0,2:]+=curvature
    system[1,:-2]-=2*curvature
    system[1,1:-1]-=2*curvature
    system[2,:-2]+=curvature
    return solveh_banded(system,right,lower=True,check_finite=True)

def fit_axis(anchors,weight,steps,reliability,fallback,pos_sigma,delta_sigma,accel,limit,angular,
             error_floor=None):
    # The confidence of an anchor is per independent frame. It does not grow
    # just because the two optical estimates came from the same pair of images.
    n=len(weight)
    anchors=anchors.copy()
    valid=np.flatnonzero(weight>0)
    total=reliability.sum(axis=0)
    average=np.sum(steps*reliability,axis=0)/np.maximum(total,.01)
    if angular:
        drift=np.cumsum(np.r_[0,np.where(total>.3,average,fallback)])
        anchors[valid]=drift[valid]+np.rad2deg(np.unwrap(np.deg2rad(anchors[valid]-drift[valid])))
    if not len(valid):
        raise ValueError("At least one absolute anchor is required")
    estimate=np.interp(np.arange(n),valid,anchors[valid])
    # A low-precision point already has low weight. Rejecting it as an
    # outlier at a much finer resolution can erase an entire corner.
    cutoff=pos_sigma*2.8
    if error_floor is not None:
        cutoff=np.maximum(cutoff,error_floor)
    # Start with a loose penalty and tighten gradually. Extremely different
    # anchors may come from a repeated wall or an occluding character.
    for i in range(9):
        scale=max(1.,8/2**i)
        observed=(estimate-anchors)/(cutoff*scale)
        a=weight/(1+observed**2)**.8/(pos_sigma**2)
        slope=np.diff(estimate)
        slip=(steps-slope)/(delta_sigma*scale*3.)
        b=reliability/(1+slip**2)**.58/(delta_sigma**2)
        mass=b.sum(axis=0)
        # During an interrupted track a small prior avoids an unconstrained
        # angle wrapping between landmarks. Gaps retain low support.
        prior=np.where(total<.16,1./(limit*.55)**2,.001/(delta_sigma**2))
        rhs=(b*steps).sum(axis=0)+prior*fallback
        mass+=prior
        if i>=2:
            hard=np.maximum(0,abs(slope)-limit)
            barrier=np.minimum(100.,7*hard/(delta_sigma**2))
            mass+=barrier
            rhs+=barrier*np.sign(slope)*limit
        acceleration=np.diff(slope)
        c=1/(accel**2*np.sqrt(1+(acceleration/(2*accel))**2))
        estimate=solve_band(anchors,a,rhs/mass,mass,c)
    return estimate

def fuse(first,last,anchors,seeds,traces,angular_tracking,fps=30.,speed=320.,orientation=None,
         position_error=None):
    """anchors columns: frame,x,y,z,yaw,pitch,confidence.

    Optional orientation rows contain frame, yaw, pitch, yaw weight, pitch weight.
    They cannot constrain translation or increase the reported position support.
    Optional position_error pairs are frame and positional error in scene units.
    They set a lower bound on the outlier scale, without changing observation weights.
    The last frame is included. Support and residual are diagnostic quantities,
    not a probability of exact input recovery.
    """
    if last<=first or first<0 or fps<=0 or speed<=0:
        raise ValueError("Invalid interval")
    n=last-first+1
    positions=np.zeros((n,5))
    weight=np.zeros(n)
    if not np.isfinite(anchors).all() or not np.isfinite(traces).all():
        raise ValueError("Invalid measurement")
    for row in anchors:
        frame=int(row[0])-first
        if 0<=frame<n and weight[frame]<row[6]:
            positions[frame]=row[1:6]
            weight[frame]=row[6]
    delta,precision=local_steps(first,last,seeds,traces)
    camera=angular_tracking[first+1:last+1]
    view=positions[:,3:].copy()
    view_weight=np.tile(weight[:,None],(1,2))
    if orientation is not None:
        orientation=np.asarray(orientation,dtype=float)
        if (orientation.ndim!=2 or orientation.shape[1]!=5 or not np.isfinite(orientation).all()
                or np.any(np.abs(orientation[:,2])>90) or np.any(orientation[:,3:]<0)
                or np.any(orientation[:,3:]>1) or np.any(orientation[:,0]%1)):
            raise ValueError("Invalid independent camera angles")
        for row in orientation:
            frame=int(row[0])-first
            if 0<=frame<n:
                use=row[3:]>view_weight[frame]
                view[frame,use]=row[1:3][use]
                view_weight[frame,use]=row[3:][use]
    tolerance=None
    if position_error is not None:
        bounds=np.asarray(position_error,dtype=float)
        if (bounds.ndim!=2 or bounds.shape[1]!=2 or not np.isfinite(bounds).all()
                or np.any(bounds[:,0]%1) or np.any(bounds[:,1]<0)
                or len(np.unique(bounds[:,0]))!=len(bounds)):
            raise ValueError("Invalid position uncertainty")
        tolerance=np.zeros(n)
        for index,error in bounds:
            frame=int(index)-first
            if 0<=frame<n:
                tolerance[frame]=error
    result=np.zeros((n,5))
    for axis in range(5):
        angle=axis>=3
        fallback=camera[:,axis-3] if angle else np.zeros(n-1)
        vmax=(740 if angle else 670 if axis==2 else speed+12)/fps
        measured=view[:,axis-3] if angle else positions[:,axis]
        w=view_weight[:,axis-3] if angle else weight
        result[:,axis]=fit_axis(measured,w,delta[:,:,axis],precision,
            fallback,.45 if angle else 2.,.19 if angle else .91,1.1 if angle else 2.6,vmax,axis==3,
            None if angle else tolerance)
    residue=result-positions
    residue[:,3]=short_arc(residue[:,3])
    residual=np.linalg.norm(residue[:,:3],axis=1)+2*np.linalg.norm(residue[:,3:5],axis=1)
    quality=weight/(1+(residual/12)**2)
    residual[weight==0]=np.nan
    coverage=np.max(precision,axis=0)
    supported=np.minimum(1,np.r_[coverage[0],coverage]*2.2)
    agreement=np.linalg.norm(delta[0]-delta[1],axis=1)
    consistency=np.where(np.min(precision,axis=0)>0,1/(1+(agreement/6)**2),.62)
    forward=quality.copy()
    back=quality.copy()
    for i in range(n-1):
        factor=np.exp(-1/(fps*2.5))*min(1,.1+coverage[i]*2.6)
        forward[i+1]=max(forward[i+1],forward[i]*factor)
        j=n-i-2
        factor=np.exp(-1/(fps*2.5))*min(1,.1+coverage[j]*2.6)
        back[j]=max(back[j],back[j+1]*factor)
    score=np.maximum(quality,np.maximum(forward,back)*np.r_[1,consistency]*supported)
    return PoseInterval(first,last,result,score,supported,residual)
